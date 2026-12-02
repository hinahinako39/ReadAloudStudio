using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio.Pages;

public partial class HomePage : UserControl
{
    internal event Action? RefreshRequested;
    internal event Action<int>? GoalRequested;
    internal event Action<HomeTarget, bool, bool>? OpenRequested;
    internal event Action<string?>? MapRequested;
    internal event Action<string?,string?>? DrillRequested;
    internal event Action? WordbookRequested;
    private HomeDashboard? dashboard;
    private int goal = 20;
    private string? error;
    private bool wide = true;
    private DateTime clock = DateTime.Now;
    private static CultureInfo Culture => CultureInfo.CurrentUICulture;

    public HomePage()
    {
        InitializeComponent();
        GoalChoice.ItemsSource = Enumerable.Range(1, 20).Select(step => step * 5);
    }

    internal bool CanUseShortcut => dashboard != null && GoalEditor.Visibility != Visibility.Visible;
    internal void ContinueReading()
    {
        if (dashboard != null) OpenRequested?.Invoke(dashboard.Resume, false, false);
    }

    internal void SetClock(DateTime now)
    {
        clock = now;
        Greeting.Text = Tr(now.Hour switch { >= 5 and < 12 => "HomeMorning", >= 12 and < 18 => "HomeAfternoon", _ => "HomeEvening" });
        bool chinese = LanguageCode == Chinese;
        CalendarDate.SetResourceReference(TextBlock.FontFamilyProperty, chinese ? "Font.UI" : "Font.Reading");
        CalendarDate.FontStyle = chinese ? FontStyles.Normal : FontStyles.Italic;
        CalendarDate.Text = now.ToString(Tr("HomeDateFormat"), Culture);
    }

    internal void BeginLoading()
    {
        dashboard = null;
        error = null;
        GoalEditor.Visibility = Sheet.Visibility = Visibility.Collapsed;
        ShowNotice();
    }
    internal void FailLoading(string detail)
    {
        dashboard = null;
        Sheet.Visibility = Visibility.Collapsed;
        error = detail;
        ShowNotice();
    }

    private void ShowNotice()
    {
        Remaining.Text = "";
        AutomationProperties.SetName(Remaining, "");
        Notice.Visibility = Visibility.Visible;
        NoticeText.Text = error == null ? Tr("HomeLoading") : Tr("HomeFailed");
        NoticeText.ToolTip = error;
        Retry.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ShowDashboard(HomeDashboard data)
    {
        dashboard = data;
        Notice.Visibility = Visibility.Collapsed;
        Sheet.Visibility = Visibility.Visible;
        RenderReading(data);
        RenderGoal(data);
        var priority = data.Plan.Items.FirstOrDefault(item => !data.Completed.Contains(item));
        Exercises.ItemsSource = data.Plan.Items.Select(item => new ExerciseRow(item, data.Completed.Contains(item), item == priority)).ToArray();
        NoExercises.Visibility = data.Plan.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var sounds = data.Stats.Weakest.Take(3).Select(p => data.Stats.Phonemes.FirstOrDefault(s => s.Phone == p))
            .OfType<PhonemeStats>().Where(s => s.Reliable && s.Accuracy.HasValue).Select(s => new SoundRow(s)).ToArray();
        WeakSounds.ItemsSource = sounds;
        NoSounds.Visibility = sounds.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Recent.ItemsSource = data.Recent.Select(row => new RecentRow(row.Take, row.FirstSentence)).ToArray();
        NoRecent.Visibility = data.Recent.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void RefreshLanguage()
    {
        SetClock(clock);
        if (dashboard != null) ShowDashboard(dashboard);
        else ShowNotice();
    }

    private Run Highlight(string text)
    {
        var run = new Run(text);
        run.SetResourceReference(TextElement.BackgroundProperty, "MarkerInk");
        return run;
    }

    private void RenderReading(HomeDashboard data)
    {
        var take = data.Latest;
        var section = take?.Sections.ElementAtOrDefault(data.Resume.Index);
        string sentence = section?.Reference ?? data.Resume.Text;
        ReadingHeading.Text = Tr(take == null ? "HomeStartHere" : "HomeContinue");
        ReadingTitle.Text = MainWindow.ReadingTitle(data.Resume.Text, take?.Sections.FirstOrDefault()?.Reference, take?.SentencePractice?.Passage);
        ReadingTitle.Visibility = ReadingTitle.Text == sentence && section == null ? Visibility.Collapsed : Visibility.Visible;
        Reading.Text = sentence;
        Reading.Inlines.Clear();
        Reading.Inlines.Add(Highlight(sentence));
        AutomationProperties.SetName(Reading, sentence);
        bool passage = take is { Sections.Count: >= 2 };
        SentenceNumber.Visibility = passage ? Visibility.Visible : Visibility.Collapsed;
        if (passage) SentenceNumber.Text = Tr("HomePosition", data.Resume.Index + 1, take!.Sections.Count);
        SectionMarks.Children.Clear();
        if (take != null)
        {
            int count = Math.Max(1, take.Sections.Count);
            for (int i = 0; i < count; i++)
            {
                var part = take.Sections.ElementAtOrDefault(i);
                bool reliable = part?.Reliable ?? take.Reliable;
                var score = reliable ? ScoreText.Value(part?.Scores ?? take.Scores) : null;
                // Prepared sections carry only text boundaries. Older assessed sections can have evidence without a status.
                bool needsReview = !reliable && (part == null
                    || part.Status is "scored" or "review" or "missing" or "partial" or "ambiguous" or "unlocated"
                    || string.IsNullOrEmpty(part.Status) && (part.Reasons.Count > 0 || part.Scores.Count > 0 || !string.IsNullOrWhiteSpace(part.Transcript)));
                AddMark(i, count, score, needsReview, i == data.Resume.Index);
            }
        }
        SectionMarks.Visibility = take == null ? Visibility.Collapsed : Visibility.Visible;
        ResumeButton.Content = Tr(take == null ? "HomeStartAction" : "HomeContinueAction");
    }

    private void AddMark(int index, int count, double? score, bool needsReview, bool current)
    {
        var cell = new Grid { Width = Math.Clamp(300.0 / count, 28, 64), Margin = new(0, 0, 4, 4) };
        cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var bar = new Border { Height = 9, CornerRadius = new(3), BorderThickness = new(current ? 2 : 0) };
        bar.SetResourceReference(Border.BackgroundProperty, score.HasValue ? "Text.Primary" : "Border.Default");
        bar.SetResourceReference(Border.BorderBrushProperty, "Brand.Highlight");
        cell.Children.Add(bar);
        var value = new TextBlock { Style = (Style)FindResource("ScoreNumber"), TextAlignment = TextAlignment.Center,
            Text = score?.ToString("0", Culture) ?? (needsReview ? "?" : "") };
        value.SetResourceReference(TextBlock.ForegroundProperty, ScoreText.Ink(score));
        Grid.SetRow(value, 1);
        cell.Children.Add(value);
        string label = Tr("SentenceNumber", index + 1);
        if (score.HasValue) label += " · " + Tr("OverallValue", score.Value.ToString("0.#", Culture));
        else if (needsReview) label += " · " + Tr("NeedsReview");
        cell.ToolTip = label;
        AutomationProperties.SetName(cell, label);
        SectionMarks.Children.Add(cell);
    }

    internal void SetGoal(int value)
    {
        goal = value;
        GoalEditor.Visibility = Visibility.Collapsed;
        if (dashboard != null) RenderGoal(dashboard);
    }

    private sealed record DayMark(string Label, string Description, bool Practised, bool Reached, bool Today);
    private void RenderGoal(HomeDashboard data)
    {
        var practice = data.Stats.Practice;
        int count = practice.Today.Sentences;
        int left = Math.Max(0, goal - count);
        string quantity = Tr(left == 1 ? "HomeOneSentence" : "HomeSentences", left);
        string summary = left == 0 ? Tr("HomeGoalDone") : Tr("HomeRemaining", quantity);
        Remaining.Text = summary;
        AutomationProperties.SetName(Remaining, summary);
        if (left > 0)
        {
            string[] parts = Tr("HomeRemaining").Split("{0}");
            Remaining.Inlines.Clear();
            Remaining.Inlines.Add(new Run(parts[0]));
            Remaining.Inlines.Add(Highlight(quantity));
            Remaining.Inlines.Add(new Run(parts[1]));
        }
        GoalCount.Text = count.ToString(Culture);
        GoalLabel.Text = Tr("HomeGoalLabel", goal);
        GoalBar.Maximum = goal;
        GoalBar.Value = Math.Min(count, goal);
        Streak.Text = Tr(practice.Streak == 1 ? "HomeStreakOne" : "HomeStreak", practice.Streak);
        var monday = data.Date.AddDays(-(((int)data.Date.DayOfWeek + 6) % 7));
        var daily = practice.Daily.ToDictionary(d => d.Date);
        Week.ItemsSource = Enumerable.Range(0, 7).Select(offset =>
        {
            var date = monday.AddDays(offset);
            var day = daily.GetValueOrDefault(date);
            bool today = date == data.Date;
            int attempts = today ? practice.Today.Attempts : day?.Attempts ?? 0;
            int sentences = today ? count : day?.Sentences ?? 0;
            return new DayMark(Culture.DateTimeFormat.GetAbbreviatedDayName(date.DayOfWeek),
                Tr("HomeDaySummary", date, sentences, goal, attempts), attempts > 0, sentences >= goal, today);
        }).ToArray();
    }

    private sealed record ExerciseRow(HomeExercise Item, bool Done, bool Priority)
    {
        private string TextTitle => MainWindow.ReadingTitle(Item.Target.Text, Item.Target.FirstSentence);
        public string Title => Item.Kind switch
        {
            HomeTaskKind.Finish => Tr("HomeFinishTitle", TextTitle),
            HomeTaskKind.Retake => Tr("HomeRetakeTitle", TextTitle, Item.Target.Index + 1),
            HomeTaskKind.NewText => Tr("HomeNewTitle", TextTitle),
            HomeTaskKind.PhoneDrill => Tr("HomeDrillTitle", Item.Phone),
            _ => Tr("BookHomeTitle", Item.ReviewCount > 0 ? Item.ReviewCount : Item.ReviewedToday)
        };
        public string Reason => Item.Kind switch
        {
            HomeTaskKind.Finish when Item.Low > 0 && Item.Pending > 0 => Tr("HomeLowPending", Item.Low, Item.Pending),
            HomeTaskKind.Finish when Item.Low > 0 => Tr("HomeLow", Item.Low),
            HomeTaskKind.Finish => Tr("HomePending", Item.Pending),
            HomeTaskKind.Retake when Item.Issue.Length > 0 => Tr("HomeScoreWords", Item.Score, Item.Issue),
            HomeTaskKind.Retake => Tr("HomeScoreReason", Item.Score),
            HomeTaskKind.NewText when Item.Hits > 0 => Tr("HomeContains", Item.Hits, Item.Phone),
            HomeTaskKind.NewText => Tr("HomeUnseen"),
            HomeTaskKind.PhoneDrill => Tr("HomeDrillReason"),
            HomeTaskKind.ReviewWords => Tr("BookHomeReason"),
            _ => Item.Issue
        };
        public string Estimate => Item.Kind switch {
            HomeTaskKind.PhoneDrill => Tr("DrillSixPairs"),
            HomeTaskKind.ReviewWords => Tr("BookHomeProgress", Item.ReviewedToday, Item.ReviewedToday + Item.ReviewCount),
            _ => Tr(Item.Sentences == 1 ? "HomeEstimateOne" : "HomeEstimate", Item.Sentences)
        };
        public string Action => Tr(Item.Kind switch {
            HomeTaskKind.PhoneDrill => "DrillPairs", HomeTaskKind.ReviewWords => "BookReview",
            HomeTaskKind.Retake => "HomeRetakeButton", _ => "HomeReadButton"
        });
        public string Status => Tr(Done ? "HomeChecked" : "HomeUnchecked");
    }

    private sealed record SoundRow(PhonemeStats Sound)
    {
        public string Symbol => "/" + Sound.Phone + "/";
        public double Accuracy => Sound.Accuracy!.Value;
        public string Percent => Accuracy.ToString("0%", Culture);
        private double? ChangePoints => Sound.Delta is double d ? Math.Round(100 * d, MidpointRounding.AwayFromZero) : null;
        public int ChangeDirection => Math.Sign(ChangePoints ?? 0);
        public string Change => ChangePoints is double points ? Tr("HomeDelta", points.ToString("+0;−0;0", Culture)) : "";
        public string Description => Tr("ProgressPhoneAccuracy", Symbol, Tr("ReportPhone_" + Sound.Phone), Percent);
    }

    private sealed record RecentRow(AttemptSummary Take, string? FirstSentence)
    {
        public string Title => MainWindow.ReadingTitle(Take.Reference, FirstSentence, Take.SentencePractice?.Passage);
        public string Time => Take.Created.ToLocalTime().ToString("g", Culture);
        public bool Scored => Take.Reliable && Take.Total is double number && double.IsFinite(number);
        public bool Low => Scored && Take.Total < 80;
        public string Number => Scored ? Take.Total!.Value.ToString("0.#", Culture) : "?";
        public string ScoreLabel => Scored ? Tr("OverallValue", Number) : Tr("NeedsReview");
        public string Description => Title + " · " + Time + " · " + ScoreLabel;
    }

    private void PageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool next = e.NewSize.Width >= 880;
        if (next == wide) return;
        wide = next;
        LeftColumn.Children.Clear();
        RightColumn.Children.Clear();
        Gutter.Width = new(next ? 24 : 0);
        SideWidth.Width = next ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        LeftColumn.Children.Add(ReadingCard);
        var side = next ? RightColumn : LeftColumn;
        side.Children.Add(GoalCard);
        LeftColumn.Children.Add(PlanCard);
        side.Children.Add(WeakCard);
        side.Children.Add(RecentCard);
        Grid.SetColumn(CalendarDate, next ? 1 : 0);
        Grid.SetRow(CalendarDate, next ? 0 : 1);
        CalendarDate.Margin = next ? new(16,0,0,0) : new(0,6,0,0);
    }

    private void ExerciseClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ExerciseRow row) return;
        if (row.Item.Kind==HomeTaskKind.PhoneDrill) DrillRequested?.Invoke(row.Item.Phone,row.Item.SetId);
        else if (row.Item.Kind==HomeTaskKind.ReviewWords) WordbookRequested?.Invoke();
        else OpenRequested?.Invoke(row.Item.Target, row.Item.Kind == HomeTaskKind.Retake, false);
    }
    private void RecentClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is RecentRow row)
            OpenRequested?.Invoke(new(row.Take.Reference, row.Take.Id), false, PassageReport.IsWhole(row.Take));
    }
    private void WeakClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SoundRow row) MapRequested?.Invoke(row.Sound.Phone);
    }
    private void MapClick(object sender, RoutedEventArgs e) => MapRequested?.Invoke(dashboard?.Stats.Weakest.FirstOrDefault());
    private void ResumeClick(object sender, RoutedEventArgs e) => ContinueReading();
    private void RetryClick(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();

    private void AdjustClick(object sender, RoutedEventArgs e)
    {
        GoalError.Text = "";
        GoalChoice.SelectedItem = goal;
        GoalEditor.Visibility = GoalEditor.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (GoalEditor.Visibility == Visibility.Visible) GoalChoice.Focus();
    }
    private void SaveGoalClick(object sender, RoutedEventArgs e)
    {
        if (GoalChoice.SelectedItem is int chosen) GoalRequested?.Invoke(chosen);
        if (GoalEditor.Visibility == Visibility.Collapsed) Adjust.Focus();
    }
    internal void GoalFailed(string detail) => GoalError.Text = Tr("SavePrefsFailed", detail);
    private void CancelGoalClick(object sender, RoutedEventArgs e) { GoalEditor.Visibility = Visibility.Collapsed; Adjust.Focus(); }
}
