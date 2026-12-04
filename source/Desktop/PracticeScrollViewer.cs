using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ReadAloudStudio;

public sealed class PracticeScrollViewer : ScrollViewer
{
    private readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(16) };
    private long started;
    private double from, destination;

    public PracticeScrollViewer()
    {
        timer.Tick += Advance;
        Unloaded += (_,_) => StopFollowing();
    }

    internal void FollowTo(double offset)
    {
        double target=Math.Clamp(offset,0,ScrollableHeight);
        if ((timer.IsEnabled && Math.Abs(target-destination)<1) || (!timer.IsEnabled && Math.Abs(target-VerticalOffset)<1)) return;
        destination=target;
        from=VerticalOffset;
        if (!StudioMotion.Current.Enabled)
        {
            StopFollowing();
            ScrollToVerticalOffset(target);
            return;
        }
        started=Stopwatch.GetTimestamp();
        timer.Start();
    }

    private void Advance(object? sender, EventArgs e)
    {
        if (!StudioMotion.Current.Enabled) { StopFollowing(); ScrollToVerticalOffset(destination); return; }
        double t=Math.Min(1,Stopwatch.GetElapsedTime(started).TotalMilliseconds/170);
        ScrollToVerticalOffset(destination+(from-destination)*(1-t)*(1-t)*(1-t));
        if (t>=1) StopFollowing();
    }

    internal void StopFollowing() => timer.Stop();

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        StopFollowing();
        if (VerticalScrollBarVisibility != ScrollBarVisibility.Disabled &&
            (e.Delta > 0 ? VerticalOffset > 0 : VerticalOffset < ScrollableHeight))
            base.OnMouseWheel(e);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        StopFollowing();
        base.OnPreviewMouseDown(e);
    }
}
