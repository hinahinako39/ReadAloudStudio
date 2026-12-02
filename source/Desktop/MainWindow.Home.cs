using System.Windows;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private int homeRequest;
    private DateTime homeClock;
    private readonly Dictionary<string, Task<HomeReading>> homeSamples = [];

    private void ConnectHome()
    {
        HomePage.RefreshRequested += () => _ = RefreshHome();
        HomePage.GoalRequested += value =>
        {
            int previous = prefs.DailySentenceGoal;
            prefs.DailySentenceGoal = value;
            try { prefs.Save(); HomePage.SetGoal(prefs.DailySentenceGoal); }
            catch (Exception error)
            {
                prefs.DailySentenceGoal = previous;
                HomePage.GoalFailed(Diagnostic(error.Message));
            }
        };
        HomePage.OpenRequested += async (target, retake, report) => await Safely(async () =>
        {
            if (page != StudioPage.Home || phase != Phase.Idle) return;
            if (target.AttemptId is { } id) await OpenSavedTake(id, report, target.Index, retake);
            else if (ShowPage(StudioPage.Practice))
            {
                if (sentenceSession != null) ReturnToPassage();
                reference = prefs.Reference = target.Text;
                RestorePendingForView();
                Editor.Visibility = Visibility.Collapsed;
                RenderAttempt(null, 0, -1);
                SavePrefs();
                Message(() => Tr("TextReady"));
            }
        });
        HomePage.MapRequested += phone =>
        {
            if (phase != Phase.Idle || page != StudioPage.Home) return;
            HistoryPage.RequestMap(phone);
            ShowPage(StudioPage.Progress);
        };
        HomePage.DrillRequested += OpenDrills;
        HomePage.WordbookRequested += () => SwitchPage(StudioPage.Drills, ProgressView.History, PracticeView.Textbook, openWordbook: true);
        HomePage.SetGoal(prefs.DailySentenceGoal);
        HomePage.SetClock(DateTime.Now);
    }

    private void CheckHomeClock()
    {
        if (page != StudioPage.Home || phase != Phase.Idle) return;
        var now = DateTime.Now;
        if (now.Date != homeClock.Date) { _ = RefreshHome(); return; }
        if (now.Hour != homeClock.Hour) { homeClock = now; HomePage.SetClock(now); }
    }

    private async Task RefreshHome(Task<List<AttemptSummary>>? existingHistory = null)
    {
        if (page != StudioPage.Home || closing) return;
        int request = ++homeRequest;
        bool Current() => !closing && page == StudioPage.Home && homeRequest == request;
        homeClock = DateTime.Now;
        HomePage.SetClock(homeClock);
        HomePage.BeginLoading();
        try
        {
            var statsTask = engine.GetStatsAsync(7);
            var rowsTask = existingHistory ?? engine.History();
            var drillTask = engine.DrillSummary();
            var bookTask = engine.GetWordbook();
            await Task.WhenAll(statsTask, rowsTask, drillTask, bookTask);
            if (!Current()) return;
            var stats = await statsTask;
            var drills = await drillTask;
            var rows = await rowsTask;
            var day = DateOnly.FromDateTime(stats.Generated.LocalDateTime);
            var plan = prefs.DailyPlan;
            bool generate = plan?.Date != day || plan.Items == null;
            var recent = rows.Take(3).ToArray();
            var latest = recent.FirstOrDefault();
            var whole = rows.FirstOrDefault(PassageReport.IsWhole);
            var start = day.AddDays(-6);
            bool ThisWeek(AttemptSummary r) => HomePractice.LocalDay(r) >= start && HomePractice.LocalDay(r) <= day;
            // History already contains single-take totals. Only the lowest such take needs word evidence.
            var lowestSingle = generate ? rows.Where(r => !PassageReport.IsWhole(r) && r.Reliable && r.Total < 70 && ThisWeek(r))
                .MinBy(r => r.Total) : null;
            bool NeedsDetails(AttemptSummary r) => r == latest || r == lowestSingle || (generate && r == whole) ||
                (PassageReport.IsWhole(r) && (recent.Contains(r) || (generate ? ThisWeek(r) : HomePractice.LocalDay(r) == day)));
            var details = new Dictionary<string, Attempt>();
            foreach (var batch in rows.Where(NeedsDetails).Chunk(4))
            {
                var takes = await Task.WhenAll(batch.Select(row => engine.Get(row.Id)));
                if (!Current()) return;
                foreach (var take in takes) details[take.Id] = take;
            }
            if (generate)
            {
                var seen = rows.Select(r => HomePractice.Key(r.Reference)).ToHashSet();
                foreach (var row in rows)
                    if (row.SentencePractice is { } origin) seen.Add(HomePractice.Key(origin.Passage));
                var unseen = Examples.Where(s => !seen.Contains(HomePractice.Key(s.Text)));
                if (stats.Weakest.Count == 0) unseen = unseen.Take(1);
                var samples = new List<HomeReading>();
                foreach (var sample in unseen)
                {
                    samples.Add(await GetHomeSample(sample.Text));
                    if (!Current()) return;
                }
                var recentPassage = whole == null ? null : details[whole.Id];
                plan = HomePractice.BuildPlan(day, recentPassage, details.Values, samples, stats, drills);
                prefs.DailyPlan = plan;
                SavePrefs();
            }
            else if(!plan!.IncludesDrillCatalog)
            {
                prefs.DailyPlan=plan=HomePractice.WithDrill(plan,stats,drills);SavePrefs();
            }
            history = rows;
            var last = latest == null ? null : details[latest.Id];
            plan = HomePractice.WithWordbook(plan!, await bookTask);
            var completed = HomePractice.Completed(plan, rows, details.Values,drills);
            var reviews = recent.Select(r => new HomeReview(r, details.GetValueOrDefault(r.Id)?.Sections.FirstOrDefault()?.Reference)).ToArray();
            HomePage.ShowDashboard(new(day, stats, last, HomePractice.Resume(last, Examples[0].Text), plan!, completed, reviews));
        }
        catch (Exception error) { if (Current()) HomePage.FailLoading(Diagnostic(error.Message)); }
    }

    private async Task<HomeReading> GetHomeSample(string text)
    {
        async Task<HomeReading> Read() => HomeReading.From(text, await engine.Prepare(text, text));
        if (!homeSamples.TryGetValue(text, out var pending)) homeSamples[text] = pending = Read();
        try { return await pending; }
        catch
        {
            if (homeSamples.GetValueOrDefault(text) == pending) homeSamples.Remove(text);
            throw;
        }
    }
}
