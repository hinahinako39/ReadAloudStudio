using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio.Pages;

public partial class ReportPage : UserControl
{
    internal event Action? BackRequested, RereadRequested;
    internal event Action<string>? DrillsRequested;
    internal event Action<int, int?>? SentenceRequested;
    internal event Action<int>? RetakeRequested, RecordingRequested, ExampleRequested;

    private PassageReport? report;
    private AttemptSummary? previous;
    private Attempt? previousDetail;
    private PassageReport.TrendPoint[] points = [];
    private readonly List<Button> examples = [];
    private Func<int, bool>? canPlayExample;

    public ReportPage() => InitializeComponent();

    internal void ShowReport(PassageReport data, string title, Func<int, bool> canPlay)
    {
        ClearAttempt();
        report = data;
        canPlayExample = canPlay;
        RefreshLanguage(title);
    }

    internal void ClearAttempt()
    {
        if (report == null) return;
        report = null;
        previous = previousDetail = null;
        points = [];
        canPlayExample = null;
        examples.Clear();
        SentenceRows.Children.Clear();
        ProblemRows.Children.Clear();
    }

    internal void RefreshLanguage(string title)
    {
        if (report == null) return;
        var take = report.Take;
        PassageTitle.Text = title;
        PassageTitle.ToolTip = take.Reference;
        Metadata.Text = Tr("ReportMetadata", take.Sections.Count, Tr("ShortSeconds", take.Duration), take.Created.ToLocalTime());
        RenderScores();
        RenderSentences(take);
        RenderProblems(report);
        RenderActions(report);
    }

    internal void ShowHistory(AttemptSummary[] earlier, Attempt? detail = null)
    {
        if (report == null) return;
        previous = earlier.FirstOrDefault();
        previousDetail = detail;
        points = report.Trend(earlier);
        RenderScores();
    }

    private void RenderScores()
    {
        if (report == null) return;
        var take = report.Take;
        double? total = PassageReport.Score(take);
        Total.Text = total?.ToString("0.#") ?? "?";
        Total.SetResourceReference(TextBlock.ForegroundProperty, ScoreText.Ink(total));
        Ring.Visibility = total.HasValue ? Visibility.Visible : Visibility.Hidden;
        AutomationProperties.SetName(Total, total.HasValue ? Tr("OverallValue", Total.Text) : Tr("NeedsReview"));
        SetDelta(TotalDelta, total, previous?.Total, true);
        string reason = Reasons(take.Reasons);
        PendingReason.Text = reason.Length == 0 ? Tr("NeedsReview") : Tr("NeedsReview") + " · " + reason;
        PendingReason.Visibility = total.HasValue ? Visibility.Collapsed : Visibility.Visible;

        Metrics.Children.Clear();
        Metrics.RowDefinitions.Clear();
        AddMetric("accuracy", "Accuracy");
        AddMetric("fluency", "Fluency");
        AddMetric("prosodic", "Prosody");
        RenderTrend();
    }

    private void AddMetric(string key, string label)
    {
        int row = Metrics.RowDefinitions.Count;
        Metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        double? value = PassageReport.Score(report!.Take, key);
        var caption = new TextBlock { Style = (Style)FindResource("Caption"), Text = Tr(label) };
        var meter = new ProgressBar { Style = (Style)FindResource("Meter"), Value = value ?? 0, Margin = new(9,0,9,0),
            Visibility = value.HasValue ? Visibility.Visible : Visibility.Hidden };
        AutomationProperties.SetName(meter, Tr(label));
        var number = new TextBlock { Style = (Style)FindResource("ScoreNumber"), Text = value?.ToString("0.#") ?? "—",
            HorizontalAlignment = HorizontalAlignment.Right };
        number.SetResourceReference(TextBlock.ForegroundProperty, ScoreText.Ink(value));
        var delta = new TextBlock { Style = (Style)FindResource("Caption"), Margin = new(8,0,0,0) };
        SetDelta(delta, value, PassageReport.Score(previousDetail, key), false);
        UIElement[] cells = [caption, meter, number, delta];
        for (int col = 0; col < cells.Length; col++)
        {
            Grid.SetColumn(cells[col], col);
            Grid.SetRow(cells[col], row);
            Metrics.Children.Add(cells[col]);
        }
    }

    private static void SetDelta(TextBlock label, double? now, double? before, bool fullLabel)
    {
        if (now is not double current || before is not double last)
        {
            label.Visibility = Visibility.Collapsed;
            return;
        }
        // The engine stores marks to a tenth. Keep a small change visible as well.
        double change = Math.Round(current - last, 1, MidpointRounding.AwayFromZero);
        string number = change.ToString("+0.#;−0.#;0");
        label.Text = fullLabel ? Tr("ReportChange", number) : number;
        label.ToolTip = Tr("ReportChange", number);
        label.SetResourceReference(TextBlock.ForegroundProperty,
            change > 0 ? "Feedback.Good" : change < 0 ? "Feedback.Error" : "Text.Secondary");
        label.Visibility = Visibility.Visible;
    }

    private void RenderTrend()
    {
        TrendPanel.Visibility = points.Length >= 2 ? Visibility.Visible : Visibility.Collapsed;
        if (points.Length < 2) return;
        TrendLabel.Text = Tr("ReportTrend", points.Length);
        TrendStart.Text = points[0].Created.ToLocalTime().ToString("MM-dd HH:mm");
        TrendEnd.Text = points[^1].Created.ToLocalTime().ToString("MM-dd HH:mm");
        string series = string.Join(" · ", points.Select(PointLabel));
        AutomationProperties.SetName(TrendLine, TrendLabel.Text + " · " + series);
        TrendLine.ToolTip = series;
        DrawPlot();
    }

    private static string PointLabel(PassageReport.TrendPoint point) =>
        Tr("ReportTrendPoint", point.Created.ToLocalTime(), point.Total);

    private void PlotSizeChanged(object sender, SizeChangedEventArgs e) => DrawPlot();

    private void DrawPlot()
    {
        if (points.Length < 2 || Plot.ActualWidth <= 8) return;
        const double edge = 4;
        double width = Plot.ActualWidth - 2 * edge;
        // Label the plotted range so small changes in a run of similar scores remain legible.
        double low = Math.Max(0, 10 * Math.Floor((Math.Min(80, points.Min(p => p.Total)) - 5) / 10));
        double high = Math.Min(100, 10 * Math.Ceiling((Math.Max(80, points.Max(p => p.Total)) + 5) / 10));
        double Y(double score) => edge + (high - Math.Clamp(score, low, high)) / (high - low) * (Plot.Height - 2 * edge);
        ScaleHigh.Text = high.ToString("0"); ScaleLow.Text = low.ToString("0");
        Canvas.SetTop(ScaleHigh, Y(high) - 7);
        Canvas.SetTop(ScaleTarget, Y(80) - 7);
        Canvas.SetTop(ScaleLow, Y(low) - 7);
        TargetLine.X1 = edge; TargetLine.X2 = edge + width;
        TargetLine.Y1 = TargetLine.Y2 = Y(80);
        var line = new PointCollection();
        PlotDots.Children.Clear();
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            double x = edge + width * i / (points.Length - 1);
            double y = Y(point.Total);
            line.Add(new(x, y));
            var dot = new Ellipse { Width = 7, Height = 7, ToolTip = PointLabel(point) };
            dot.SetResourceReference(Shape.FillProperty, ScoreText.Ink(point.Total));
            Canvas.SetLeft(dot, x - 3.5); Canvas.SetTop(dot, y - 3.5);
            PlotDots.Children.Add(dot);
        }
        TrendLine.Points = line;
    }

    private void RenderSentences(Attempt take)
    {
        SentenceRows.Children.Clear();
        examples.Clear();
        for (int i = 0; i < take.Sections.Count; i++)
        {
            int index = i;
            var section = take.Sections[index];
            var row = new Grid();
            row.ColumnDefinitions.Add(new() { Width = new(30) });
            row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = new(62) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var numeral = new TextBlock { Text = (index + 1).ToString(), Style = (Style)FindResource("Caption") };
            numeral.SetResourceReference(TextBlock.ForegroundProperty, "Text.Tertiary");
            var sentence = new TextBlock { TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                LineHeight = Math.Ceiling((double)FindResource("FontSize.Preview") * 1.5) };
            sentence.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Reading");
            sentence.SetResourceReference(TextBlock.FontSizeProperty, "FontSize.Preview");
            sentence.SetResourceReference(TextBlock.ForegroundProperty, section.Reliable ? "Text.Primary" : "Feedback.Review");
            sentence.Inlines.Add(MainWindow.AnnotatedSentence(take, section, index, w => SentenceRequested?.Invoke(index, w)));
            var score = MainWindow.MarginScore(section, true, true, "0.#");
            score.HorizontalAlignment = HorizontalAlignment.Center;
            score.VerticalAlignment = VerticalAlignment.Center;

            var audio = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var mine = PlayButton("ReportPlayMine", "IconHeadphones", index, () => RecordingRequested?.Invoke(index));
            mine.IsEnabled = section.CanPlay;
            if (!section.CanPlay) mine.ToolTip = Tr("ReportNoRecordingRange");
            var model = PlayButton("ReportPlayExample", "IconSpeaker", index, () => ExampleRequested?.Invoke(index));
            audio.Children.Add(mine); audio.Children.Add(model);
            examples.Add(model);

            row.Children.Add(numeral);
            Grid.SetColumn(sentence, 1); row.Children.Add(sentence);
            Grid.SetColumn(score, 2); row.Children.Add(score);
            Grid.SetColumn(audio, 3); row.Children.Add(audio);
            var rule = new Border { Child = row, BorderThickness = new(0,0,0,i == take.Sections.Count-1 ? 0 : 1), Padding = new(0,10,0,10) };
            rule.SetResourceReference(Border.BorderBrushProperty, "Border.Default");
            SentenceRows.Children.Add(rule);
        }
        if (canPlayExample != null) UpdateExampleButtons(canPlayExample);
    }

    private Button PlayButton(string key, string icon, int index, Action play)
    {
        string label = Tr(key, index + 1);
        var button = new Button { Style = (Style)FindResource("RoundPlayback"), Content = label, ToolTip = label };
        button.SetResourceReference(TagProperty, icon);
        AutomationProperties.SetName(button, label);
        ToolTipService.SetShowOnDisabled(button, true);
        button.Click += (_,_) => play();
        return button;
    }

    internal void UpdateExampleButtons(Func<int, bool> canPlay)
    {
        for (int i = 0; i < examples.Count; i++)
        {
            examples[i].IsEnabled = canPlay(i);
            examples[i].ToolTip = examples[i].IsEnabled ? examples[i].Content : Tr("ReportNoExampleRange");
        }
    }

    private void RenderProblems(PassageReport data)
    {
        ProblemRows.Children.Clear();
        if (data.Problems.Length == 0)
        {
            string text = data.FlaggedWords.Length > 0 ? Tr("ReportFlaggedWords", string.Join(", ", data.FlaggedWords)) :
                Tr(data.Take.Sections.Any(s => s.Reliable) ? "ReportNoFlags" : "ReportNoReliable");
            ProblemRows.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var problem in data.Problems)
        {
            var sound = new TextBlock { Text = "/" + problem.Phone + "/", HorizontalAlignment = HorizontalAlignment.Center };
            sound.SetResourceReference(TextBlock.FontFamilyProperty, "Font.IPA");
            sound.SetResourceReference(TextBlock.FontSizeProperty, "FontSize.Title");
            sound.SetResourceReference(TextBlock.ForegroundProperty, "Feedback.Error");
            var frame = new Border { Child = sound, MinWidth = 48, Padding = new(5,1,5,1), Margin = new(0,0,10,0),
                BorderThickness = new(1.5), CornerRadius = new(4), VerticalAlignment = VerticalAlignment.Top };
            frame.SetResourceReference(Border.BorderBrushProperty, "Feedback.ErrorMark");
            DockPanel.SetDock(frame, Dock.Left);
            var name = new TextBlock { Text = Tr("ReportPhone_" + problem.Phone), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            var words = new TextBlock { Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
                Text = Tr("ReportSoundCount", problem.Count) + " · " + string.Join(", ", problem.Words) };
            ProblemRows.Children.Add(new DockPanel { Margin = new(0,5,0,7), Children = { frame, new StackPanel { Children = { name, words } } } });
        }
    }

    private void RenderActions(PassageReport data)
    {
        int index = data.LowestSection >= 0 ? data.LowestSection : FirstToReview(data.Take);
        FocusSentence.Content = Tr(data.LowestSection >= 0 ? "ReportRetakeSentence" : "ReportReviewSentence", index + 1);
        var problem = data.Problems.FirstOrDefault();
        DrillAction.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        if (problem == null) return;
        string label = Tr("ReportDrill", problem.Phone);
        var content = new TextBlock();
        PhoneticText.Render(content, label);
        DrillAction.Content = content;
        AutomationProperties.SetName(DrillAction, label);
    }

    private static int FirstToReview(Attempt take) => Math.Max(0, take.Sections.FindIndex(s => !s.Reliable));

    private void FocusSentenceClick(object sender, RoutedEventArgs e)
    {
        if (report == null) return;
        if (report.LowestSection >= 0) RetakeRequested?.Invoke(report.LowestSection);
        else SentenceRequested?.Invoke(FirstToReview(report.Take), null);
    }
    private void BackClick(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
    private void AgainClick(object sender, RoutedEventArgs e) => RereadRequested?.Invoke();
    private void DrillClick(object sender, RoutedEventArgs e)
    {
        if(report?.Problems.FirstOrDefault() is { } problem)DrillsRequested?.Invoke(problem.Phone);
    }

    private void LayoutSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool wide = e.NewSize.Width >= 872;
        Gutter.Width = new(wide ? 32 : 0);
        SideWidth.Width = wide ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(Sidebar, wide ? 0 : 1);
        Grid.SetColumn(Sidebar, wide ? 2 : 0);
        Sidebar.Margin = wide ? new Thickness(0) : new Thickness(0,16,0,0);
        bool compact = e.NewSize.Width < 720;
        Grid.SetColumn(ReadAgain, compact ? 0 : 1);
        Grid.SetRow(ReadAgain, compact ? 1 : 0);
        ReadAgain.Margin = compact ? new Thickness(0,9,0,0) : new Thickness(0);
    }
}
