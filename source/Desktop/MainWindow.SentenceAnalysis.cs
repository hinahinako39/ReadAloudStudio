using System.Windows;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private sealed record SentenceCacheKey(string TakeId,int Section,string Language,string Model,string Endpoint,string Payload);
    private readonly Dictionary<SentenceCacheKey,SentenceReview> sentenceCache=[];
    private SentenceCacheKey? sentenceKey;
    private SentenceMaterial? sentenceMaterial;
    private SentenceReview? sentenceReview;
    private bool sentenceBusy;

    private void ResetSentenceAnalysis()
    {
        sentenceKey=null;
        sentenceMaterial=null;
        sentenceReview=null;
        SentenceSummary.Text=SentenceNote.Text=SentenceRemainder.Text="";
        SentenceSummary.Visibility=Visibility.Visible;
        SentenceRemainder.Visibility=Visibility.Collapsed;
        SentenceRows.ItemsSource=null;
    }

    private void SetSentenceMaterial(AnalysisKey key,SentenceMaterial input)
    {
        sentenceMaterial=input;
        if (input.Changes.Count==0)
        {
            SentenceSummary.Text=Tr("SentenceMatch");
            if (findings.Any(f=>f.Kind=="acoustic")) SentenceNote.Text=Tr("SentenceMatchHint");
        }
        else
        {
            sentenceKey=new(key.Take.Id,key.Section,key.Language,key.Model,key.Endpoint,input.Payload(key.Language));
            sentenceReview=sentenceCache.GetValueOrDefault(sentenceKey);
            if (sentenceReview!=null) RenderSentenceReview(sentenceReview);
            else
            {
                SentenceSummary.Text=Tr("SentenceReady",input.Changes.Count);
                SentenceNote.Text=coachSettings.CurrentProvider==null ? Tr("CoachSetupFirst") :
                    coachSettings.CurrentProvider==CoachProvider.BuiltIn || IsLoopbackCoach() ? Tr("SentenceLocal") : Tr("SentenceCloud");
            }
        }
        UpdateAnalysisControls();
    }

    private void RenderSentenceReview(SentenceReview report)
    {
        PhoneticText.Render(SentenceSummary,report.Summary);
        SentenceSummary.Visibility=report.Summary.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        SentenceRows.ItemsSource=report.Findings;
        PhoneticText.Render(SentenceRemainder,report.Remaining);
        SentenceRemainder.Visibility=report.Remaining.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        SentenceNote.Text=Tr("SentenceAttribution",CurrentModelName());
    }

    private async void AnalyseSentenceClick(object sender,RoutedEventArgs e)
    {
        if (phase!=Phase.Idle || analysisBusy || sentenceBusy || sentenceReview!=null || analysisLifetime==null ||
            sentenceMaterial is not { } input || sentenceKey is not { } key) return;
        var token=analysisLifetime.Token;
        sentenceBusy=true;
        SentenceNote.Text=Tr("SentenceWorking",CurrentModelName());
        UpdateAnalysisControls();
        try
        {
            var connection=coachSettings.Current() ?? throw new InvalidOperationException(Tr("CoachSetupFirst"));
            var report=await SentenceCoach.Analyse(connection,input,key.Payload,key.Language,token);
            if (token.IsCancellationRequested) return;
            if (sentenceCache.Count>=48) sentenceCache.Remove(sentenceCache.Keys.First());
            sentenceCache[key]=report;
            sentenceReview=report;
            RenderSentenceReview(report);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            SentenceSummary.Text=Tr("SentenceFallback");
            PhoneticText.Render(SentenceRemainder,string.Join(Environment.NewLine+Environment.NewLine,input.Changes.Select(s=>
                s.Quotation+Environment.NewLine+Tr("SentenceSupport",string.Join(Environment.NewLine,
                    input.Bases(s,key.Language).Where(b=>b!=For(key.Language,"SpanTextOnly")))))));
            SentenceRemainder.Visibility=Visibility.Visible;
            SentenceNote.Text=ex.Message;
        }
        finally { if (!token.IsCancellationRequested) { sentenceBusy=false; UpdateAnalysisControls(); } }
    }
}
