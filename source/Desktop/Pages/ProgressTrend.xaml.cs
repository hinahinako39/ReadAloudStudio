using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio.Pages;

public partial class ProgressTrend : UserControl
{
    private sealed record Day(DateOnly Date, double? Average, double Minutes);
    private Day[] days = [];
    private int inspected = -1;
    private readonly ToolTip dayTip = new();

    public ProgressTrend() => InitializeComponent();

    internal void ShowDays(IEnumerable<PracticeDay> daily, IReadOnlyList<AttemptSummary>? history, string historyNotice)
    {
        var volume = daily.OrderBy(day => day.Date).ToArray();
        days = [];
        inspected = -1;
        if (history != null && volume.Length > 0)
        {
            // Daily buckets already use the engine's local calendar. Keep gaps and zero-minute days on the same axis.
            var scores = history.Where(row => row.Reliable && row.Total is double score && double.IsFinite(score))
                .GroupBy(row => DateOnly.FromDateTime(row.Created.LocalDateTime))
                .Where(group => group.Key >= volume[0].Date && group.Key <= volume[^1].Date)
                .ToDictionary(group => group.Key, group => group.Average(row => row.Total!.Value));
            days = volume.Select(day => new Day(day.Date, scores.TryGetValue(day.Date, out double value) ? value : null, day.Seconds / 60)).ToArray();
        }
        int scored = days.Count(day => day.Average.HasValue);
        bool visible = scored >= 2;
        Graph.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Notice.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        Notice.Text = history == null ? historyNotice : Tr("ProgressTrendTooFew");
        if (!visible)
        {
            ScoreLine.Points = new PointCollection();
            ScorePoints.Data = MinuteBars.Data = null;
            return;
        }
        FirstDate.Text = days[0].Date.ToString("d", CultureInfo.CurrentUICulture);
        LastDate.Text = days[^1].Date.ToString("d", CultureInfo.CurrentUICulture);
        AutomationProperties.SetName(ScoreLine, Tr("ProgressTrendSummary", FirstDate.Text, LastDate.Text, scored));
        ScorePlot.ToolTip = VolumePlot.ToolTip = dayTip;
        Draw();
    }

    private void ChartResized(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && Graph.Visibility == Visibility.Visible) Draw();
    }

    private void Draw()
    {
        double width = ScorePlot.ActualWidth;
        if (days.Length < 2 || width < 2) return;
        var scored = days.Where(day => day.Average.HasValue).ToArray();
        if (scored.Length < 2) return;
        double low = Math.Max(0, 10 * Math.Floor((Math.Min(80, scored.Min(d => d.Average!.Value)) - 5) / 10));
        double high = Math.Min(100, 10 * Math.Ceiling((Math.Max(80, scored.Max(d => d.Average!.Value)) + 5) / 10));
        double step = width / days.Length;
        double barWidth = Math.Min(7, step * .7);
        double topMinutes = Math.Ceiling(days.Max(day => day.Minutes));
        double Y(double value) => 7 + (high - Math.Clamp(value, low, high)) / (high - low) * (ScorePlot.Height - 14);
        High.Text = high.ToString("0"); Low.Text = low.ToString("0");
        Canvas.SetTop(High, Y(high) - 7); Canvas.SetTop(Target, Y(80) - 7); Canvas.SetTop(Low, Y(low) - 7);
        ReferenceLine.Y1 = ReferenceLine.Y2 = Y(80);
        ReferenceLine.X2 = Baseline.X2 = width;
        Baseline.Y1 = Baseline.Y2 = VolumePlot.Height - .5;
        VolumeHigh.Text = topMinutes.ToString("0", CultureInfo.CurrentUICulture);
        var points = new PointCollection();
        var dots = new GeometryGroup();
        var bars = new GeometryGroup();
        for (int i = 0; i < days.Length; i++)
        {
            double x = (i + .5) * step;
            if (days[i].Average is double average)
            {
                var at = new Point(x, Y(average));
                points.Add(at);
                double radius = Math.Clamp(step * .22, 1.2, 3);
                dots.Children.Add(new EllipseGeometry(at, radius, radius));
            }
            if (days[i].Minutes > 0 && topMinutes > 0)
            {
                double height = days[i].Minutes / topMinutes * (VolumePlot.Height - 2);
                bars.Children.Add(new RectangleGeometry(new Rect(x - barWidth / 2, VolumePlot.Height - 1 - height, barWidth, height)));
            }
        }
        points.Freeze(); dots.Freeze(); bars.Freeze();
        ScoreLine.Points = points; ScorePoints.Data = dots; MinuteBars.Data = bars;
    }

    private void InspectDay(object sender, MouseEventArgs e)
    {
        var plot = (Canvas)sender;
        if (days.Length == 0 || plot.ActualWidth <= 0) return;
        int index = Math.Clamp((int)(e.GetPosition(plot).X / plot.ActualWidth * days.Length), 0, days.Length - 1);
        if (inspected == index) return;
        inspected = index;
        var day = days[index];
        string score = day.Average?.ToString("0.#", CultureInfo.CurrentUICulture) ?? "—";
        dayTip.Content = Tr("ProgressTrendDay", day.Date, score, day.Minutes);
    }
}
