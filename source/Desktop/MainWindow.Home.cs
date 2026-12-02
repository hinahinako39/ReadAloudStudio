using System.Windows;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private int homeRequest;
    private DateTime homeClock;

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
            else OpenLibraryReading(target.Text);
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

    private async Task RefreshHome(Task<List<AttemptSummary>>? existingHistory = null, List<LibraryText>? startupLibrary = null)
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
            var catalogTask = startupLibrary == null ? ReadLibrary() : Task.FromResult(startupLibrary);
            await Task.WhenAll(statsTask, rowsTask, drillTask, bookTask, catalogTask);
            if (!Current()) return;
            var stats = await statsTask;
            var drills = await drillTask;
            var rows = await rowsTask;
            var day = DateOnly.FromDateTime(stats.Generated.LocalDateTime);
            var plan = prefs.DailyPlan;
            var catalog = await catalogTask;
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
            IEnumerable<LibraryText> Unseen()
            {
                var seen = rows.Select(r => LibraryCatalog.Key(r.Reference)).ToHashSet();
                foreach (var row in rows)
                    if (row.SentencePractice is { } origin) seen.Add(LibraryCatalog.Key(origin.Passage));
                return catalog.Where(t => !seen.Contains(LibraryCatalog.Key(t.Body)));
            }
            if (generate)
            {
                var recentPassage = whole == null ? null : details[whole.Id];
                plan = HomePractice.BuildPlan(day, recentPassage, details.Values, Unseen(), stats, drills);
            }
            else if (plan?.Items is { } existingItems)
            {
                var assigned = existingItems.FirstOrDefault(t => t.Kind == HomeTaskKind.NewText);
                if (!plan.IncludesLibrary || (assigned == null ? Unseen().Any() : LibraryCatalog.Find(assigned.Target.Text) == null))
                {
                    bool keep = assigned != null && LibraryCatalog.Find(assigned.Target.Text) != null &&
                        HomePractice.Completed(plan, rows, details.Values, drills).Contains(assigned);
                    plan = keep ? plan with { IncludesLibrary = true } : HomePractice.WithLibrary(plan, Unseen(), stats.Weakest);
                }
                if (!plan.IncludesDrillCatalog) plan = HomePractice.WithDrill(plan, stats, drills);
            }
            if (!ReferenceEquals(prefs.DailyPlan, plan)) { prefs.DailyPlan = plan; SavePrefs(); }
            history = rows;
            var last = latest == null ? null : details[latest.Id];
            plan = HomePractice.WithWordbook(plan!, await bookTask);
            var completed = HomePractice.Completed(plan, rows, details.Values,drills);
            var reviews = recent.Select(r => new HomeReview(r, details.GetValueOrDefault(r.Id)?.Sections.FirstOrDefault()?.Reference)).ToArray();
            HomePage.ShowDashboard(new(day, stats, last, HomePractice.Resume(last, catalog.FirstOrDefault()?.Body ?? reference), plan!, completed, reviews));
        }
        catch (Exception error) { if (Current()) HomePage.FailLoading(Diagnostic(error.Message)); }
    }

}
