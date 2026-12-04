using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using InkPath = System.Windows.Shapes.Path;

namespace ReadAloudStudio;

public sealed class HandwrittenNote : TextBlock
{
    public HandwrittenNote()
    {
        LineHeight = double.NaN;
        LineStackingStrategy = LineStackingStrategy.MaxHeight;
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

// The button and its text keep their usual input and UI Automation behaviour.
// The two paths share the text's coordinates and contribute nothing to its desired size.
public sealed class PaperWordButton : Button
{
    internal const double NoteLane = 24;
    internal bool PronunciationIssue { get; init; }
    internal bool Omission { get; init; }
    internal int WordLength { get; init; }
    internal string? Note { get; init; }
    private readonly List<Rect> wordLines = [];
    private double underlineOffset;
    internal event EventHandler? InkPositionChanged;

    internal Point? VisibleAnchor(Rect viewport)
    {
        for (int i=wordLines.Count-1; i>=0; i--)
        {
            var visible = Rect.Intersect(wordLines[i],viewport);
            if (visible.IsEmpty || visible.Width<1 || visible.Height<1) continue;
            return new Point(visible.Right,Math.Clamp(wordLines[i].Top+underlineOffset,visible.Top,viewport.Bottom));
        }
        return null;
    }

    private InkPath? marker, wave;
    private bool current, pending, dirty = true;
    private int pendingMarkerDuration;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        marker = GetTemplateChild("Marker") as InkPath;
        wave = GetTemplateChild("WaveUnderline") as InkPath;
        if (GetTemplateChild("HandNote") is TextBlock note)
        {
            note.Text = Note ?? "";
            note.Visibility = Note == null ? Visibility.Collapsed : Visibility.Visible;
        }
        SetCurrent(current);
        InvalidateInk();
    }

    internal void SetCurrent(bool selected,int duration=0)
    {
        if (current != selected) pendingMarkerDuration = selected ? duration : 0;
        current = selected;
        if (marker == null) return;
        if (selected && dirty && !TryDrawInk()) QueueInk();
        marker.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
        if (marker.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
            marker.RenderTransform = scale = new ScaleTransform();
        if (selected && pendingMarkerDuration > 0)
        {
            StudioMotion.Current.Tween(scale,ScaleTransform.ScaleXProperty,0,1,pendingMarkerDuration);
            pendingMarkerDuration = 0;
        }
        else if (!selected) StudioMotion.Current.Stop(scale,ScaleTransform.ScaleXProperty);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        InvalidateInk();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        InvalidateInk();
    }

    private void InvalidateInk()
    {
        dirty = true;
        wordLines.Clear();
        QueueInk();
    }

    private void QueueInk()
    {
        if (pending || marker == null || !(current || PronunciationIssue || Omission)) return;
        pending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(() =>
        {
            pending = false;
            if (dirty) TryDrawInk();
        }));
    }

    private bool TryDrawInk()
    {
        if (IsArrangeValid && Content is TextBlock { IsArrangeValid:true } label &&
            label.IsDescendantOf(this) && label.Inlines.FirstInline is Run run)
            DrawInk(label,run);
        return !dirty;
    }

    private void DrawInk(TextBlock label, Run run)
    {
        var end = run.ContentStart.GetPositionAtOffset(WordLength);
        if (end == null || marker == null || wave == null) return;
        Point origin = label.TranslatePoint(new Point(),this);
        double baseline = label.BaselineOffset;
        if (!double.IsFinite(baseline)) baseline = label.FontFamily.Baseline * label.FontSize;
        // BaselineOffset already includes leading above the first line's text rectangle.
        underlineOffset = baseline-run.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top+9;
        wordLines.Clear();
        var bands = new GeometryGroup();
        var curve = new StreamGeometry();
        using (var drawing = curve.Open())
        {
            // WPF supplies the actual advance, including shaping and wrapping, at the current DPI.
            for (var start = run.ContentStart; start.CompareTo(end)<0;)
            {
                var next = start.GetLineStartPosition(1);
                var stop = next != null && next.CompareTo(end)<0 ? next : end;
                if (stop.CompareTo(start)<=0) break;
                var first = start.GetCharacterRect(LogicalDirection.Forward);
                var last = stop.GetCharacterRect(LogicalDirection.Backward);
                if (!first.IsEmpty && !last.IsEmpty && last.Right>first.Left)
                {
                    var line = new Rect(origin.X+first.Left,origin.Y+first.Top,last.Right-first.Left,first.Height);
                    bands.Children.Add(new RectangleGeometry(new Rect(line.X,line.Y+.56*line.Height,line.Width,.36*line.Height)));
                    wordLines.Add(line);
                    if (PronunciationIssue) DrawWave(drawing,line.Left,line.Right,line.Top+underlineOffset);
                }
                start = stop;
            }
        }
        bands.Freeze();
        curve.Freeze();
        marker.Data = bands;
        wave.Data = PronunciationIssue ? curve : null;
        dirty = false;
        InkPositionChanged?.Invoke(this,EventArgs.Empty);
    }

    internal void AnimateWave(int delay)
    {
        if (dirty) TryDrawInk();
        if (wave?.Data != null && PronunciationIssue) MainWindow.DrawStroke(wave,250,delay);
    }

    internal void FinishWave()
    {
        if (wave == null) return;
        StudioMotion.Current.Stop(wave,InkPath.StrokeDashOffsetProperty);
        wave.StrokeDashArray = null;
    }

    internal static void DrawWave(StreamGeometryContext drawing, double left, double right, double y)
    {
        const double wavelength = 12, amplitude = 1.7, frequency = 2*Math.PI/wavelength;
        // WPF omits non-fillable figures when flattening a geometry to measure its stroke.
        // Both wave Paths have a null Fill, so the open figure is still drawn with the pen alone.
        drawing.BeginFigure(new Point(left,y),true,false);
        // Cubic Hermite segments follow the sine and its tangent, including the last partial period.
        for (double x=left; x<right;)
        {
            double next = Math.Min(x+wavelength/4,right), step = (next-x)/3;
            double a = (x-left)*frequency, b = (next-left)*frequency;
            double y0 = y+amplitude*Math.Sin(a), y1 = y+amplitude*Math.Sin(b);
            drawing.BezierTo(new Point(x+step,y0+step*amplitude*frequency*Math.Cos(a)),
                new Point(next-step,y1-step*amplitude*frequency*Math.Cos(b)),new Point(next,y1),true,true);
            x = next;
        }
    }
}
