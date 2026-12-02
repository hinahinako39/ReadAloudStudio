using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private readonly DispatcherTimer reportHighlight = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool highlightAfterScoring;
    private bool CanUseReport => IsReport && phase == Phase.Idle && !closing;

    private void ConnectReport()
    {
        reportHighlight.Tick += (_,_) => ClearReportHighlight();
        Report.BackRequested += () => ReturnFromReport();
        Report.SentenceRequested += (index, selected) => ReturnFromReport(index, selected);
        Report.RetakeRequested += async index => await Safely(async () =>
        {
            if (ReturnFromReport(index)) await StartSentenceRetake();
        });
        Report.RereadRequested += RereadReportPassage;
        Report.DrillsRequested += () =>
        {
            if (CanUseReport && ShowPage(StudioPage.Drills)) Message(() => Tr("ReportDrillSoon"));
        };
        Report.RecordingRequested += async index => await Safely(async () =>
        {
            if (!CanUseReport || attempt?.Sections.ElementAtOrDefault(index) is not { CanPlay: true } section) return;
            string recording = StorePaths.Audio(attempt.Id);
            await PlaySound(() => Tr("SentenceNumber", index + 1), () => player.Play(recording, section.Start, section.End, false));
        });
        Report.ExampleRequested += async index => await Safely(async () =>
        {
            if (CanUseReport && CanPlayReportExample(index) && attempt?.Sections.ElementAtOrDefault(index) is { } section)
                await PlaySectionExample(index, section.Reference);
        });
    }

    private bool CanPlayReportExample(int index)
    {
        if (SelectedVoice.Track is { } track) return track.Sections.ElementAtOrDefault(index)?.CanPlay == true;
        // A saved imported source is restored once the passage dictionary arrives.
        return prepared != null || preparedText == null ||
            prefs.ExampleSources.GetValueOrDefault(SourceKey(reference))?.StartsWith("file:", StringComparison.Ordinal) != true;
    }

    private static string ReportTitle(Attempt take) => ReadingTitle(take.Reference, take.Sections[0].Reference);

    internal static string ReadingTitle(string reference, string? firstSentence = null)
    {
        string key = SentenceKey(reference);
        var sample = Array.FindIndex(Examples, example => SentenceKey(example.Text) == key);
        if (sample >= 0) return Tr(Examples[sample].TitleKey);
        // Custom passages have no stored title. Use the first line/sentence as a heading.
        string first = (firstSentence ?? reference).Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim() ?? "";
        return first.Length > 80 ? first[..79].TrimEnd() + "…" : first.Length > 0 ? first : Tr("PassageReport");
    }

    private void HighlightReportLink(Attempt result) => highlightAfterScoring = PassageReport.Available(result);

    private void ShowReportHighlight()
    {
        if (!highlightAfterScoring || phase != Phase.Idle) return;
        highlightAfterScoring = false;
        ReportLinkHost.SetResourceReference(TextBlock.BackgroundProperty, "Brand.Highlight");
        reportHighlight.Start();
    }

    private void ClearReportHighlight()
    {
        highlightAfterScoring = false;
        reportHighlight.Stop();
        ReportLinkHost.ClearValue(TextBlock.BackgroundProperty);
    }

    private async void ReportLinkClick(object sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (IsTextbook && phase == Phase.Idle && PassageReport.Available(attempt))
            await OpenPassageReport(attempt!);
    });

    private async Task OpenPassageReport(Attempt take)
    {
        if (!PassageReport.Available(take) || !SwitchPage(StudioPage.Practice, ProgressView.History, PracticeView.Report)) return;
        int revision = pageRevision;
        bool Current() => revision == pageRevision && !closing && IsReport;
        ClearReportHighlight();
        // The textbook and both audio sources must belong to the same take as the report.
        if (attempt?.Id != take.Id || sentenceSession != null) await OpenAttempt(take);
        else if (!ReferenceEquals(attempt, take)) RenderAttempt(take, sectionIndex, word);
        if (!Current()) return;
        var data = new PassageReport(attempt!);
        Report.ShowReport(data, ReportTitle(data.Take), CanPlayReportExample);
        Message(() => Tr("PassageReport"));
        try
        {
            if (!await LoadPageHistory()) return;
            var earlier = data.EarlierTakes(history);
            Report.ShowHistory(earlier);
            if (earlier.Length == 0 || PassageReport.Score(data.Take) == null) return;
            var detail = await engine.Get(earlier[0].Id);
            if (Current()) Report.ShowHistory(earlier, detail);
        }
        catch (Exception) when (!Current()) { }
    }

    private bool ReturnFromReport(int? index = null, int? selected = null)
    {
        if (!CanUseReport || !ShowPage(StudioPage.Practice)) return false;
        if (index.HasValue) SelectSection(index.Value, selected);
        RequestPaperPosition();
        Message(() => Tr("GoToSentence", sectionIndex + 1));
        return true;
    }

    private void RereadReportPassage()
    {
        if (!CanUseReport) return;
        Editor.Visibility = Visibility.Collapsed;
        RestorePendingForView();
        // Supersede any outstanding prepare tied to the historical selection.
        if (prepared == null) preparedText = null;
        RenderAttempt(null, 0, -1);
        ShowPage(StudioPage.Practice);
        Message(() => Tr("TextReady"));
    }
}
