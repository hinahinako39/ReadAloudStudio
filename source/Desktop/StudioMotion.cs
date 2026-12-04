using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ReadAloudStudio;

public sealed class StudioMotion : INotifyPropertyChanged
{
    public static StudioMotion Current { get; } = new();
    public bool Enabled => SystemParameters.ClientAreaAnimation && !Preferences.Current.ReduceMotion;
    public event PropertyChangedEventHandler? PropertyChanged;
    private readonly Dictionary<(DependencyObject,DependencyProperty), AnimationClock> clocks = [];

    private StudioMotion() => SystemParameters.StaticPropertyChanged += (_,e) =>
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Application.Current?.Dispatcher.InvokeAsync(Refresh,DispatcherPriority.Send);
    };

    internal void Refresh()
    {
        if (!Enabled)
            foreach (var (target, property) in clocks.Keys.ToArray()) Stop(target,property);
        PropertyChanged?.Invoke(this,new(nameof(Enabled)));
    }

    internal static void SetReduced(bool reduced)
    {
        var prefs = Preferences.Current;
        if (prefs.ReduceMotion == reduced) return;
        prefs.ReduceMotion = reduced;
        try { prefs.Save(); }
        catch { prefs.ReduceMotion = !reduced; throw; }
        Current.Refresh();
    }

    private static readonly CubicEase Ease = new() { EasingMode=EasingMode.EaseOut };
    private static TimeSpan Ms(double value) => TimeSpan.FromMilliseconds(value);

    internal void Tween(DependencyObject target, DependencyProperty property, double from, double to,
        int duration, int delay=0, Action? completed=null)
    {
        Stop(target,property);
        // These presentation properties are owned by this effect. Keep the real destination after the clock detaches.
        target.SetValue(property,to);
        if (!Enabled || from == to) { completed?.Invoke(); return; }
        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior=FillBehavior.Stop };
        frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(from,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (delay > 0) frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(from,KeyTime.FromTimeSpan(Ms(delay))));
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(to,KeyTime.FromTimeSpan(Ms(delay+duration)),Ease));
        Start(target,property,frames,completed);
    }

    internal void Pulse(DependencyObject target, DependencyProperty property, double from, double to, int halfCycle, RepeatBehavior repeat)
    {
        Stop(target,property);
        target.SetValue(property,from);
        if (Enabled) Start(target,property,new DoubleAnimation(from,to,Ms(halfCycle)) {
            AutoReverse=true, RepeatBehavior=repeat, EasingFunction=Ease, FillBehavior=FillBehavior.Stop },null);
    }

    internal void Stop(DependencyObject target, DependencyProperty property)
    {
        if (!clocks.Remove((target,property),out var old)) return;
        Apply(target,property,null);
        old.Controller?.Remove();
    }

    private void Start(DependencyObject target, DependencyProperty property, AnimationTimeline animation, Action? completed)
    {
        var clock = (AnimationClock)animation.CreateClock(true);
        clocks[(target,property)] = clock;
        clock.Completed += (_,_) =>
        {
            if (clocks.GetValueOrDefault((target,property)) != clock) return;
            Stop(target,property);
            completed?.Invoke();
        };
        Apply(target,property,clock);
    }

    private static void Apply(DependencyObject target, DependencyProperty property, AnimationClock? clock)
    {
        if (target is UIElement element) element.ApplyAnimationClock(property,clock);
        else ((Animatable)target).ApplyAnimationClock(property,clock);
    }
}
