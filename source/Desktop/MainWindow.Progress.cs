using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private int progressStatsRequest, progressHistoryRequest;
    private bool IsProgressHistory => page == StudioPage.Progress && progressView == ProgressView.History;

    private void ConnectProgress()
    {
        HistoryPage.StatsRequested += async () => await RefreshProgressStats();
        HistoryPage.HistoryRequested += async () => await RefreshProgressHistory();
        HistoryPage.CompareRequested += CompareClick;
        HistoryPage.PracticeRequested += () =>
        {
            if (ShowPage(StudioPage.Practice)) Message(() => Tr("NavPractice"));
        };
        HistoryPage.DrillRequested += phone =>
        {
            if (!ShowPage(StudioPage.Drills)) return;
            DrillsPage.TargetPhone = phone;
            Message(() => Tr("ReportDrillSoon"));
        };
        HistoryPage.TakeRequested += async (row, report) => await Safely(() => OpenSavedTake(row.Id, report));
    }

    private async Task RefreshProgressStats()
    {
        if (!IsProgressHistory || closing) return;
        int request = ++progressStatsRequest;
        bool Current() => !closing && IsProgressHistory && request == progressStatsRequest;
        HistoryPage.BeginStatistics();
        try
        {
            var stats = await engine.GetStatsAsync(HistoryPage.Days);
            if (Current()) HistoryPage.ShowStatistics(stats);
        }
        catch (Exception error) { if (Current()) HistoryPage.FailStatistics(error.Message); }
    }

    private async Task RefreshProgressHistory()
    {
        if (!IsProgressHistory || closing) return;
        int request = ++progressHistoryRequest;
        bool Current() => !closing && IsProgressHistory && request == progressHistoryRequest;
        HistoryPage.BeginHistory();
        try
        {
            var rows = await engine.History();
            if (!Current()) return;
            history = rows;
            HistoryPage.ShowHistory(rows);
            Message(() => Tr("HistoryStatus"));
        }
        catch (Exception error) { if (Current()) HistoryPage.FailHistory(error.Message); }
    }

    private async Task OpenSavedTake(string id, bool report, int? index = null, bool retake = false)
    {
        if (phase != Phase.Idle || !(IsProgressHistory || page == StudioPage.Home)) return;
        int revision = ++pageRevision;
        var item = await engine.Get(id);
        if (closing || revision != pageRevision || phase != Phase.Idle) return;
        if (report)
        {
            await OpenPassageReport(item);
            return;
        }
        phase = Phase.Preparing; Controls();
        try { await OpenAttempt(item); }
        finally { phase = Phase.Idle; Controls(); }
        if (closing || !ShowPage(StudioPage.Practice)) return;
        if (index.HasValue && PassageReport.Available(item)) SelectSection(index.Value);
        RequestPaperPosition();
        if (retake && PassageReport.Available(item)) await StartSentenceRetake();
        else Message(() => Tr("HistoryOpened", item.Engine));
    }
}
