using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio.Pages;

public partial class ProgressPage : UserControl
{
    internal event Action? StatsRequested, HistoryRequested, PracticeRequested;
    internal event RoutedEventHandler? CompareRequested;
    internal event Action<string>? DrillRequested;
    internal event Action<AttemptSummary, bool>? TakeRequested;
    internal int Days { get; private set; } = 30;

    private const int BatchSize = 35;
    private readonly Dictionary<string, Button> cells = [];
    private PracticeStats? statistics;
    private IReadOnlyList<AttemptSummary>? records;
    private Dictionary<string, PhonemeStats> sounds = [];
    private string? selected, statsError, historyError, requestedPhone;

    private sealed record Band(string Label, string Fill, string Ink, string Border);
    private static readonly Band Mastery = new("ProgressBandMastered", "Feedback.Good", "Feedback.OnMark", "Feedback.Good");
    private static readonly Band Good = new("ProgressBandGood", "Feedback.GoodSoft", "Feedback.Good", "Feedback.Good");
    private static readonly Band Practice = new("ProgressBandPractice", "Feedback.ErrorSoft", "Feedback.Error", "Feedback.Error");
    private static readonly Band Weak = new("ProgressBandWeak", "Feedback.Error", "Feedback.OnMark", "Feedback.Error");
    private static readonly Band Insufficient = new("ProgressBandInsufficient", "Surface.Card", "Text.Tertiary", "Text.Tertiary");

    public ProgressPage()
    {
        InitializeComponent();
        var rp = PassageReport.RpPhones;
        AddCells(Consonants, rp.Skip(PassageReport.RpVowelCount));
        AddCells(Vowels, rp.Take(PassageReport.RpVowelCount));
        AddLegend();
        UpdateRanges();
    }

    private static Band Level(PhonemeStats sound) => !sound.Reliable ? Insufficient : sound.Accuracy switch
    {
        >= .85 => Mastery, >= .75 => Good, >= .60 => Practice, >= 0 => Weak, _ => Insufficient
    };

    private static string Percent(double fraction) => fraction.ToString("0.#%", CultureInfo.CurrentUICulture);

    private static string AccuracyPercent(double fraction)
    {
        string percent = Percent(fraction);
        // A rounded label must not place the cell in a higher band than the measured fraction.
        foreach (double boundary in new[] { .60, .75, .85 })
            if (fraction < boundary && percent == Percent(boundary)) return "<" + percent;
        return percent;
    }

    private void AddCells(Panel group, IEnumerable<string> phones)
    {
        foreach (string phone in phones)
        {
            var cell = new Button { Content = phone, Style = (Style)FindResource("PhoneCell") };
            cell.Click += (_,_) => SelectPhone(phone);
            cells.Add(phone, cell);
            group.Children.Add(cell);
        }
    }

    private void AddLegend()
    {
        foreach (var band in new[] { Mastery, Good, Practice, Weak, Insufficient })
        {
            var swatch = new Rectangle { Width = 14, Height = 14, RadiusX = 3, RadiusY = 3, StrokeThickness = 1 };
            swatch.SetResourceReference(Shape.FillProperty, band.Fill);
            swatch.SetResourceReference(Shape.StrokeProperty, band.Border);
            if (band == Insufficient) swatch.StrokeDashArray = new DoubleCollection { 3,2 };
            var label = new TextBlock { Style = (Style)FindResource("Caption"), Margin = new(4,0,0,0) };
            label.SetResourceReference(TextBlock.TextProperty, "Ui." + band.Label);
            Legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0,2,10,2), Children = { swatch, label } });
        }
    }

    private void PageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool wide = e.NewSize.Width >= 880;
        Numbers.Columns = wide ? 4 : 1;
        Gap.Width = new(wide ? 24 : 0);
        SideWidth.Width = new(wide ? 2 : 0, wide ? GridUnitType.Star : GridUnitType.Pixel);
        Grid.SetColumn(DetailCard, wide ? 2 : 0);
        Grid.SetRow(DetailCard, wide ? 0 : 1);
        DetailCard.Margin = wide ? new Thickness(0) : new Thickness(0,12,0,0);
        bool compact = e.NewSize.Width < 690;
        Grid.SetRow(Ranges, compact ? 1 : 0);
        Grid.SetColumn(Ranges, compact ? 0 : 1);
        Ranges.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Ranges.Margin = compact ? new Thickness(-3,8,0,0) : new Thickness(0);
    }

    internal void RequestMap(string? phone)
    {
        requestedPhone = phone;
        Days = 7;
        UpdateRanges();
    }

    internal void ClearMapRequest() => requestedPhone = null;

    private void RangeClick(object sender, RoutedEventArgs e)
    {
        int days = int.Parse((string)((Button)sender).Tag, CultureInfo.InvariantCulture);
        if (days == Days) return;
        ClearMapRequest();
        Days = days;
        UpdateRanges();
        StatsRequested?.Invoke();
    }

    private void UpdateRanges()
    {
        foreach (Button button in Ranges.Children)
        {
            bool active = (string)button.Tag == Days.ToString(CultureInfo.InvariantCulture);
            Selector.SetIsSelected(button, active);
            AutomationProperties.SetItemStatus(button, active ? Tr("ProgressSelected") : "");
        }
    }

    internal void BeginStatistics()
    {
        statistics = null;
        statsError = null;
        ShowStatsNotice();
    }

    internal void FailStatistics(string detail)
    {
        statistics = null;
        statsError = detail;
        ShowStatsNotice();
    }

    private void ShowStatsNotice()
    {
        // Keep the record list in place during a range change while the last statistics are dimmed.
        if (statsError != null) Statistics.Visibility = Visibility.Collapsed;
        Statistics.IsEnabled = false;
        Statistics.Opacity = .3;
        StatsNotice.Visibility = Visibility.Visible;
        StatsMessage.Text = Tr(statsError == null ? "ProgressLoading" : "ProgressStatsFailed");
        StatsMessage.ToolTip = statsError == null ? null : Diagnostic(statsError);
        RetryStats.Visibility = statsError == null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ShowStatistics(PracticeStats data)
    {
        statistics = data;
        statsError = null;
        sounds = data.Phonemes.Where(p => cells.ContainsKey(p.Phone)).ToDictionary(p => p.Phone);
        selected = requestedPhone != null && cells.ContainsKey(requestedPhone) ? requestedPhone :
            data.Weakest.FirstOrDefault(sounds.ContainsKey) ?? cells.Keys.FirstOrDefault(phone => sounds.GetValueOrDefault(phone)?.Occurrences > 0);
        RenderStatistics(data);
        if (requestedPhone != null && cells.TryGetValue(requestedPhone, out var target)) target.BringIntoView();
        ClearMapRequest();
    }

    private void RenderStatistics(PracticeStats data)
    {
        Statistics.Visibility = Visibility.Visible;
        Statistics.IsEnabled = true;
        Statistics.Opacity = 1;
        StatsNotice.Visibility = Visibility.Collapsed;
        var activity = data.Practice;
        EmptyPeriod.Visibility = activity.Attempts == 0 ? Visibility.Visible : Visibility.Collapsed;
        Average.Text = activity.AverageTotal?.ToString("0.#", CultureInfo.CurrentUICulture) ?? "—";
        Average.SetResourceReference(TextBlock.ForegroundProperty, activity.AverageTotal.HasValue ? ScoreText.Ink(activity.AverageTotal) : "Text.Tertiary");
        SetChange(AverageChange, activity.AverageTotal - activity.PreviousAverageTotal, "ProgressScoreChange");
        Attempts.Text = activity.Attempts.ToString(CultureInfo.CurrentUICulture);
        Minutes.Text = Tr("ProgressRecordedMinutes", activity.Daily.Sum(day => day.Seconds) / 60);
        Mastered.Text = $"{sounds.Values.Count(p => Level(p) == Mastery)} / {cells.Count}";
        Streak.Text = Tr(activity.Streak == 1 ? "ProgressOneDay" : "ProgressDays", activity.Streak);

        foreach (var (phone, cell) in cells)
        {
            var entry = sounds.GetValueOrDefault(phone) ?? new PhonemeStats { Phone = phone };
            var band = Level(entry);
            cell.DataContext = entry;
            cell.Tag = band == Insufficient ? "—" : AccuracyPercent(entry.Accuracy!.Value);
            cell.SetResourceReference(Control.BackgroundProperty, band.Fill);
            cell.SetResourceReference(Control.ForegroundProperty, band.Ink);
            cell.SetResourceReference(Control.BorderBrushProperty, band.Border);
            string name = Tr("ReportPhone_" + phone);
            string label = band == Insufficient ? Tr("ProgressPhoneInsufficient", phone, name) : Tr("ProgressPhoneAccuracy", phone, name, cell.Tag);
            AutomationProperties.SetName(cell, label);
            cell.ToolTip = band == Insufficient ? Tr("ProgressNeedMoreHelp") : Tr("ProgressPhoneAccuracy", "/" + phone + "/", name, cell.Tag);
        }
        RenderSelection();
        UpdateTrend();
    }

    private static void SetChange(TextBlock block, double? change, string key)
    {
        if (change is not double number || !double.IsFinite(number)) { block.Visibility = Visibility.Collapsed; return; }
        number = Math.Round(number, 1, MidpointRounding.AwayFromZero);
        block.Text = Tr(key, number.ToString("+0.#;−0.#;0", CultureInfo.CurrentUICulture));
        block.SetResourceReference(TextBlock.ForegroundProperty, number > 0 ? "Feedback.Good" : number < 0 ? "Feedback.Error" : "Text.Secondary");
        block.Visibility = Visibility.Visible;
    }

    private void SelectPhone(string phone)
    {
        if (statistics == null) return;
        selected = phone;
        RenderSelection();
    }

    private void RenderSelection()
    {
        foreach (var (phone, cell) in cells)
        {
            Selector.SetIsSelected(cell, phone == selected);
            AutomationProperties.SetItemStatus(cell, phone == selected ? Tr("ProgressSelected") : "");
        }
        Detail.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
        ChoosePhone.Visibility = selected == null ? Visibility.Visible : Visibility.Collapsed;
        if (selected == null) return;
        var entry = (PhonemeStats)cells[selected].DataContext;
        var band = Level(entry);
        PhoneSymbol.Text = "/" + selected + "/";
        PhoneName.Text = Tr("ReportPhone_" + selected);
        PhoneFrame.SetResourceReference(Border.BorderBrushProperty, band.Border);
        PhoneSymbol.SetResourceReference(TextBlock.ForegroundProperty, band.Border);
        Precision.Text = entry.Accuracy is double accuracy
            ? Tr(entry.Reliable ? "ProgressAccuracy" : "ProgressSampleAccuracy", AccuracyPercent(accuracy))
            : Tr("ProgressBandInsufficient");
        SetChange(AccuracyChange, entry.Delta * 100, "ProgressAccuracyChange");
        MoreEvidence.Visibility = band == Insufficient ? Visibility.Visible : Visibility.Collapsed;
        MoreEvidence.Text = band == Insufficient ? Tr("ProgressNeedOccurrences", Math.Max(0, 10 - entry.Occurrences)) : "";

        Confusions.Children.Clear();
        if (entry.Problems > 0)
        {
            foreach (var item in entry.Confusions)
            {
                var text = new TextBlock { Margin = new(0,0,12,4) };
                PhoneticText.Render(text, "/" + item.Heard + "/ · " + Percent((double)item.Count / entry.Problems));
                Confusions.Children.Add(text);
            }
        }
        ConfusionBlock.Visibility = Confusions.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Words.Text = string.Join(", ", entry.Words.Select(w => w.Word));
        WordsBlock.Visibility = entry.Words.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void BeginHistory()
    {
        records = null;
        historyError = null;
        RenderHistory(0);
        UpdateTrend();
    }

    internal void FailHistory(string detail)
    {
        records = null;
        historyError = detail;
        RenderHistory(0);
        UpdateTrend();
    }

    internal void ShowHistory(IReadOnlyList<AttemptSummary> rows)
    {
        records = rows;
        historyError = null;
        RenderHistory(BatchSize);
        UpdateTrend();
    }

    internal void RefreshLanguage()
    {
        UpdateRanges();
        RenderHistory(HistoryRows.Items.Count);
        if (statistics != null) RenderStatistics(statistics);
        else ShowStatsNotice();
    }

    private void UpdateTrend()
    {
        if (statistics != null) Trend.ShowDays(statistics.Practice.Daily, records,
            Tr(historyError == null ? "ProgressLoadingHistory" : "ProgressTrendNeedsHistory"));
    }

    private sealed record HistoryEntry(AttemptSummary Take)
    {
        public string Title => MainWindow.ReadingTitle(Take.Reference, parentPassage: Take.SentencePractice?.Passage);
        public bool HasScore => Take.Reliable && Take.Total is double value && double.IsFinite(value);
        public bool LowScore => HasScore && Take.Total < 80;
        public bool Whole => PassageReport.IsWhole(Take);
        public string Number => HasScore ? Take.Total!.Value.ToString("0.#", CultureInfo.CurrentUICulture) : "?";
        public string ScoreLabel => HasScore ? Tr(Take.SentenceCount > 0 ? "ReferenceScoreValue" : "OverallValue", Number) : Tr("NeedsReview");
        public string OpenName => Tr("ProgressOpenNamed", Title + " · " + Take.Label);
        public string ReportName => Tr("PassageReport") + " · " + Take.Label;
        public string Info
        {
            get
            {
                var parts = new List<string> { Take.Created.ToLocalTime().ToString("G", CultureInfo.CurrentUICulture), Tr("ShortSeconds", Take.Duration) };
                if (Take.SentenceCount > 0) parts.Add(Tr("ScoredCount", Take.AssessedCount, Take.SentenceCount));
                if (Take.SentencePractice is { } origin) parts.Add(Tr("RetakeNumber", origin.SectionIndex + 1));
                parts.Add(Take.AccentLabel);
                return string.Join("  ·  ", parts);
            }
        }
    }

    private void RenderHistory(int count)
    {
        HistoryRows.Items.Clear();
        HistoryCaption.Text = records == null ? Tr(historyError == null ? "ProgressLoadingHistory" : "ProgressHistoryFailed") :
            records.Count == 0 ? Tr("HistoryEmpty") : Tr("HistoryCount", records.Count);
        HistoryCaption.ToolTip = historyError == null ? null : Diagnostic(historyError);
        RetryHistory.Visibility = historyError != null ? Visibility.Visible : Visibility.Collapsed;
        AppendHistory(count);
    }

    private void AppendHistory(int count)
    {
        if (records != null)
            foreach (var take in records.Skip(HistoryRows.Items.Count).Take(count)) HistoryRows.Items.Add(new HistoryEntry(take));
        MoreRecords.Visibility = records != null && HistoryRows.Items.Count < records.Count ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RequestTake(object sender, bool report)
    {
        if (((FrameworkElement)sender).DataContext is HistoryEntry row) TakeRequested?.Invoke(row.Take, report);
    }

    private void EntryClicked(object sender, MouseButtonEventArgs e) => RequestTake(sender, false);
    private void RecordOpenClick(object sender, RoutedEventArgs e) => RequestTake(sender, false);
    private void RecordReportClick(object sender, RoutedEventArgs e) => RequestTake(sender, true);
    private void MoreClick(object sender, RoutedEventArgs e) => AppendHistory(BatchSize);
    private void CompareClick(object sender, RoutedEventArgs e) => CompareRequested?.Invoke(this, e);
    private void PracticeClick(object sender, RoutedEventArgs e) => PracticeRequested?.Invoke();
    private void DrillClick(object sender, RoutedEventArgs e) { if (selected != null) DrillRequested?.Invoke(selected); }
    private void RetryStatsClick(object sender, RoutedEventArgs e) => StatsRequested?.Invoke();
    private void RetryHistoryClick(object sender, RoutedEventArgs e) => HistoryRequested?.Invoke();
}
