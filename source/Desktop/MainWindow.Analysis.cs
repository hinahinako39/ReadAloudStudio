using System.Windows;
using System.Windows.Controls;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private CoachSettings coachSettings = new();
    private sealed record AnalysisKey(Attempt Take, int Section, string Language, string Model, string Endpoint);
    private AnalysisKey? analysisKey;
    private sealed record AdviceKey(string TakeId, int Section, string Model, string Endpoint, string Language, string Reference, string Transcript, CoachFinding Finding);
    private readonly Dictionary<AdviceKey,CoachAdvice> adviceCache = [];
    private AdviceKey? activeAdviceKey;
    private CancellationTokenSource? analysisLifetime;
    private List<CoachFinding> findings = [];
    private CoachAdvice? advice;
    private bool analysisBusy;
    private int findingFocus = -1, findingIndex;
    private bool hasSoundContrast;

    private void RefreshModelLabel()
    {
        coachSettings = CoachSettings.Read();
        var provider = coachSettings.CurrentProvider;
        string name = provider == CoachProvider.BuiltIn ? Tr("LocalQwen") :
            provider == null ? Tr("CoachUnconfigured") : coachSettings.Profiles.GetValueOrDefault(provider.Id)?.Model ?? provider.Label;
        ModelLabel.Text = Tr("ModelMenu",name);
        CoachSettingsButton.ToolTip = Tr("CoachSettings") + " · " + (provider?.Label ?? name) + " · " + name;
    }

    private void TranscriptLayoutChanged(object sender,SizeChangedEventArgs e)
    {
        bool stack = e.NewSize.Width < 515;
        Grid.SetColumn(AnalysisPanel,stack ? 0 : 1);
        Grid.SetRow(AnalysisPanel,stack ? 1 : 0);
        Grid.SetColumnSpan(TranscriptDetails,stack ? 2 : 1);
        Grid.SetColumnSpan(AnalysisPanel,stack ? 2 : 1);
        AnalysisPanel.Padding = stack ? new Thickness(0,9,0,3) : new Thickness(12,3,0,3);
        AnalysisPanel.Margin = stack ? new Thickness(0,6,0,0) : new Thickness(0);
        AnalysisPanel.BorderThickness = stack ? new Thickness(0,1,0,0) : new Thickness(1,0,0,0);
    }

    private void CancelAnalysis()
    {
        analysisLifetime?.Cancel();
        analysisLifetime?.Dispose();
        analysisLifetime = null;
        analysisBusy = false;
        sentenceBusy = false;
    }

    private void RefreshAnalysis()
    {
        if (page != StudioPage.Practice) return;
        var provider = coachSettings.CurrentProvider;
        var profile = provider == null ? null : coachSettings.Profiles.GetValueOrDefault(provider.Id);
        var key = attempt == null ? null : new AnalysisKey(attempt,CurrentSection?.Index ?? -1,LanguageCode,
            (provider?.Id ?? "") + "/" + CurrentModelName(),profile?.Address ?? "");
        if (key == analysisKey) return;
        CancelAnalysis();
        analysisKey = key;
        findings = []; advice = null; activeAdviceKey = null; findingFocus = -1; findingIndex=0; hasSoundContrast=false;
        AnalysisBody.Text = AnalysisNote.Text = "";
        ResetSentenceAnalysis();
        WordEvidencePanel.Visibility=Visibility.Collapsed;
        UpdateAnalysisControls();
        if (key == null) return;
        analysisLifetime = new();
        _ = LoadAnalysis(key,CurrentSection,analysisLifetime.Token);
    }

    private async Task LoadAnalysis(AnalysisKey key,ReadingSection? section,CancellationToken token)
    {
        string target = section?.Reference ?? key.Take.Reference;
        string transcript = section?.Transcript ?? key.Take.Transcript;
        bool reliable=section?.Reliable ?? key.Take.Reliable;
        bool unlocated=section?.Status is "ambiguous" or "missing" or "unlocated" or "partial";
        if (!transcript.Any(char.IsAsciiLetterOrDigit) || unlocated)
        {
            AnalysisBody.Text = Tr("EvidenceUncertain");
            SentenceSummary.Text=Tr(unlocated ? "SentenceUnaligned" : "SentenceNoTranscript");
            return;
        }
        SentenceSummary.Text=AnalysisBody.Text=Tr("EvidenceLoading");
        try
        {
            var evidence = await engine.Evidence(target,transcript,token);
            if (token.IsCancellationRequested) return;
            int first=section?.FirstWord ?? 0;
            if (reliable)
            {
                findings=CoachFinding.Collect(evidence.Words,key.Take.Words,first,
                    section?.WordCount ?? key.Take.Words.Count,key.Take.BritishReference);
                DisplayAnalysis();
                WordEvidencePanel.Visibility=findings.Count>0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else AnalysisBody.Text=Tr("EvidenceUncertain");
            SetSentenceMaterial(key,SentenceMaterial.From(target,transcript,evidence,key.Take.Words,first,
                reliable && key.Take.BritishReference));
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception) { SentenceSummary.Text=AnalysisBody.Text=Tr("EvidenceFailed"); }
    }

    private void DisplayAnalysis()
    {
        if (findings.Count == 0)
        {
            AnalysisBody.Text = Tr("EvidenceQuiet");
            UpdateAnalysisControls();
            return;
        }
        var selected = findings[findingIndex];
        if (analysisKey is not { } key) return;
        activeAdviceKey = new(key.Take.Id,key.Section,key.Model,key.Endpoint,key.Language,
            CurrentSection?.Reference ?? key.Take.Reference,CurrentSection?.Transcript ?? key.Take.Transcript,selected);
        advice=adviceCache.GetValueOrDefault(activeAdviceKey);
        hasSoundContrast=SoundContrast.For(selected,key.Language).CanExplain;
        findingFocus = selected.Index;
        string description = selected.Description;
        if (advice != null)
        {
            string comparison=selected.Alternative.Length>0 ? "/"+selected.Alternative+"/" : Tr("CoachAbsentForm");
            description += Environment.NewLine + "/"+selected.Target+"/ · " + advice.Target +
                Environment.NewLine+comparison+" · "+advice.Contrast+
                Environment.NewLine+Tr("CoachTryLine",advice.Practice ?? selected.PracticeCue);
        }
        PhoneticText.Render(AnalysisBody, description);
        AnalysisNote.Text = advice != null ? Tr(advice.Practice==null ? "CoachLocalDrill" : "CoachGroundedBy",CurrentModelName()) :
            !hasSoundContrast ? Tr("CoachEvidenceOnly") :
            coachSettings.CurrentProvider == null ? Tr("CoachSetupFirst") :
            Tr(coachSettings.CurrentProvider == CoachProvider.BuiltIn || IsLoopbackCoach() ? "EvidenceLocal" : "EvidenceCloud");
        UpdateAnalysisControls();
    }

    private bool IsLoopbackCoach() => coachSettings.CurrentProvider is { } provider &&
        coachSettings.Profiles.TryGetValue(provider.Id,out var profile) &&
        Uri.TryCreate(profile.Address,UriKind.Absolute,out var uri) && uri.IsLoopback;

    private string CurrentModelName() => coachSettings.CurrentProvider==CoachProvider.BuiltIn ? BuiltInCoach.Model : coachSettings.CurrentProvider is { } provider ?
        coachSettings.Profiles.GetValueOrDefault(provider.Id)?.Model ?? provider.Name : "";

    private void UpdateAnalysisControls()
    {
        bool canAnalyse = hasSoundContrast && coachSettings.CurrentProvider != null && advice == null;
        AnalyseTake.Visibility = canAnalyse ? Visibility.Visible : Visibility.Collapsed;
        AnalyseTake.IsEnabled = phase == Phase.Idle && !analysisBusy && !sentenceBusy;
        AnalyseSentence.Visibility=sentenceMaterial?.Changes.Count>0 && sentenceReview==null && coachSettings.CurrentProvider!=null
            ? Visibility.Visible : Visibility.Collapsed;
        AnalyseSentence.IsEnabled=phase==Phase.Idle && !sentenceBusy && !analysisBusy;
        NextFinding.Visibility = findings.Count>1 ? Visibility.Visible : Visibility.Collapsed;
        NextFinding.Content = Tr("CoachNextFinding",findingIndex+1,findings.Count);
        NextFinding.IsEnabled = phase == Phase.Idle && !analysisBusy;
        LocateFinding.Visibility = findingFocus >= 0 && findingFocus < (attempt?.Words.Count ?? 0) ? Visibility.Visible : Visibility.Collapsed;
        LocateFinding.IsEnabled = phase == Phase.Idle;
    }

    private async void AnalyseTakeClick(object sender,RoutedEventArgs e)
    {
        if (analysisLifetime == null || analysisKey is not { } key || activeAdviceKey is not { } cached ||
            analysisBusy || sentenceBusy || phase != Phase.Idle || !hasSoundContrast) return;
        var token = analysisLifetime.Token;
        analysisBusy = true;
        UpdateAnalysisControls();
        AnalysisNote.Text = Tr("AnalysisWorking",CurrentModelName());
        try
        {
            var connection = coachSettings.Current() ?? throw new InvalidOperationException(Tr("CoachSetupFirst"));
            var selection = await ReadingCoach.Diagnose(connection,CurrentSection?.Reference ?? key.Take.Reference,
                CurrentSection?.Transcript ?? key.Take.Transcript,findings[findingIndex],key.Language,token);
            if (token.IsCancellationRequested) return;
            if (adviceCache.Count >= 64) adviceCache.Remove(adviceCache.Keys.First());
            adviceCache[cached] = selection;
            advice = selection;
            DisplayAnalysis();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var f=findings[findingIndex];
            var sounds=SoundContrast.For(f,key.Language);
            string? feature=sounds.Differences.FirstOrDefault();
            string description=f.Description;
            if (feature!=null && f.Alternative.Length>0)
                description+=Environment.NewLine+Tr("CoachFallbackCompare",f.Target,sounds.Target[feature],f.Alternative,sounds.Other[feature]);
            PhoneticText.Render(AnalysisBody,description+Environment.NewLine+Tr("CoachTryLine",f.PracticeCue));
            AnalysisNote.Text=Tr("AnalysisFallback",ex.Message);
        }
        finally { if (!token.IsCancellationRequested) { analysisBusy=false; UpdateAnalysisControls(); } }
    }

    private void LocateFindingClick(object sender,RoutedEventArgs e)
    {
        if (findingFocus >= 0 && phase == Phase.Idle) SelectReaderWord(findingFocus);
    }

    private void NextFindingClick(object sender,RoutedEventArgs e)
    {
        if (analysisBusy || phase!=Phase.Idle || findings.Count<2) return;
        findingIndex=(findingIndex+1)%findings.Count;
        DisplayAnalysis();
    }
}
