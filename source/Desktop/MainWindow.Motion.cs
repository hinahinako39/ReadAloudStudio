using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using InkPath = System.Windows.Shapes.Path;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private static StudioMotion Motion => StudioMotion.Current;
    private readonly List<(Canvas Layer, InkPath Stroke, Hyperlink Link)> previewWaves = [];
    private DispatcherOperation? correctionLayout;
    private bool breathing, navSlidePending;
    private Button? navTarget;
    private (double X, double Width)? navDestination;
    private readonly TranslateTransform pageOffset = new();

    private void ConnectMotion()
    {
        PageFrame.RenderTransform = pageOffset;
        FeedbackColumn.SizeChanged += (_,_) => PositionMargin();
        PracticePage.SizeChanged += (_,_) => PositionMargin();
        Navigation.SizeChanged += (_,_) => MoveNavHighlight(false);
        Navigation.LayoutUpdated += NavLayoutUpdated;
        foreach (Button button in Navigation.Children)
        {
            button.MouseEnter += (_,_) => ScaleNavIcon(button,true);
            button.MouseLeave += (_,_) => ScaleNavIcon(button,false);
        }
        RecordButton.Loaded += (_,_) => UpdateRecordMotion();
        RecordButton.IsEnabledChanged += (_,_) => UpdateRecordMotion();
        DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty,typeof(Button))
            .AddValueChanged(RecordButton,RecordPressChanged);
        Motion.PropertyChanged += MotionChanged;
    }

    private void DisconnectMotion()
    {
        Motion.PropertyChanged -= MotionChanged;
        Navigation.LayoutUpdated -= NavLayoutUpdated;
        DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty,typeof(Button))
            .RemoveValueChanged(RecordButton,RecordPressChanged);
        ClearReportHighlight();
        UpdateRecordMotion();
    }

    private void MotionChanged(object? sender,PropertyChangedEventArgs e)
    {
        if (!Motion.Enabled)
        {
            FinishCorrectionInk();
            FinishScoreAnimation();
            foreach (Button button in Navigation.Children) ScaleNavIcon(button,false);
            RecordPressChanged(this,EventArgs.Empty);
        }
        UpdateRecordMotion();
        MoveNavHighlight(false);
    }

    private void NavLayoutUpdated(object? sender,EventArgs e) => MoveNavHighlight(false);

    private void MoveNavHighlight(bool animate)
    {
        navSlidePending |= animate && navDestination != null;
        if (Navigation == null || !Navigation.IsArrangeValid) return;
        var button = navTarget;
        if (button == null || !button.IsArrangeValid || button.ActualWidth < 1) return;
        double x = button.TranslatePoint(new Point(),Navigation).X, width = button.ActualWidth;
        bool slide = navSlidePending && Motion.Enabled;
        navSlidePending = false;
        if (navDestination == (x,width)) return;
        navDestination = (x,width);
        var group = (TransformGroup)NavHighlight.RenderTransform;
        var scale = (ScaleTransform)group.Children[0];
        var shift = (TranslateTransform)group.Children[1];
        double proportion = width/NavHighlight.Width;
        Motion.Tween(scale,ScaleTransform.ScaleXProperty,slide ? scale.ScaleX : proportion,proportion,220);
        Motion.Tween(shift,TranslateTransform.XProperty,slide ? shift.X : x,x,220);
        NavHighlight.Visibility = Visibility.Visible;
    }

    private static T? VisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent,i);
            if (child is T found) return found;
            if (VisualChild<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static ScaleTransform WritableScale(FrameworkElement element)
    {
        if (element.RenderTransform is ScaleTransform { IsFrozen: false } scale) return scale;
        element.RenderTransformOrigin = new Point(.5,.5);
        var local = new ScaleTransform();
        element.RenderTransform = local;
        return local;
    }

    private static void ScaleNavIcon(Button button,bool hover)
    {
        if (VisualChild<LucideIcon>(button) is not { } icon) return;
        var scale = WritableScale(icon);
        double size = hover && Motion.Enabled ? 1.08 : 1;
        Motion.Tween(scale,ScaleTransform.ScaleXProperty,scale.ScaleX,size,150);
        Motion.Tween(scale,ScaleTransform.ScaleYProperty,scale.ScaleY,size,150);
    }

    private void AnimatePageEntry() => AnimateEntry(PageFrame,pageOffset);

    private static void AnimateEntry(FrameworkElement surface,TranslateTransform offset)
    {
        Motion.Tween(surface,OpacityProperty,0,1,180);
        Motion.Tween(offset,TranslateTransform.YProperty,8,0,180);
    }

    private void RecordPressChanged(object? sender,EventArgs e)
    {
        if (RecordButton.Template?.FindName("RecordFace",RecordButton) is not Grid face) return;
        var scale = WritableScale(face);
        double size = Motion.Enabled && RecordButton.IsPressed ? .96 : 1;
        Motion.Tween(scale,ScaleTransform.ScaleXProperty,scale.ScaleX,size,150);
        Motion.Tween(scale,ScaleTransform.ScaleYProperty,scale.ScaleY,size,150);
    }

    private void UpdateRecordMotion()
    {
        if (RecordButton.Template?.FindName("RecordHalo",RecordButton) is not FrameworkElement halo) return;
        bool on = !closing && IsTextbook && phase == Phase.Recording && Motion.Enabled;
        if (on == breathing) return;
        breathing = on;
        var scale = WritableScale(halo);
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
        {
            if (on) Motion.Pulse(scale,property,1,1.06,800,RepeatBehavior.Forever);
            else { Motion.Stop(scale,property); scale.SetValue(property,1d); }
        }
    }

    private static readonly DependencyProperty CountedScoreProperty = DependencyProperty.RegisterAttached(
        "CountedScore",typeof(double),typeof(MainWindow),new PropertyMetadata(-1d,(d,e) =>
        {
            var label = (TextBlock)d;
            string number = ((double)e.NewValue).ToString("0");
            if (label.Text != number) label.Text = number;
        }));

    private void FinishScoreAnimation()
    {
        Motion.Stop(Total,CountedScoreProperty);
        Motion.Stop(TotalRing,InkPath.StrokeDashOffsetProperty);
        TotalRing.StrokeDashArray = null;
    }

    private void FinishCorrectionInk()
    {
        correctionLayout?.Abort();
        correctionLayout = null;
        foreach (var token in readerTokens.Values) token.FinishWave();
        foreach (var (layer,path,link) in previewWaves)
        {
            Motion.Stop(path,InkPath.StrokeDashOffsetProperty);
            layer.Children.Remove(path);
            link.SetResourceReference(Inline.TextDecorationsProperty,"PaperPronunciationUnderline");
        }
        previewWaves.Clear();
    }

    internal static void DrawStroke(InkPath path,int duration,int delay,Action? completed=null)
    {
        var source = path.Stretch == Stretch.None ? path.Data : path.RenderedGeometry;
        if (source == null) { completed?.Invoke(); return; }
        var geometry = source.GetFlattenedPathGeometry(.2,ToleranceType.Absolute);
        double length = 0;
        foreach (var figure in geometry.Figures)
        {
            var at = figure.StartPoint;
            foreach (var segment in figure.Segments)
            {
                if (segment is PolyLineSegment poly)
                    foreach (var next in poly.Points) { length += (next-at).Length; at=next; }
                else if (segment is LineSegment line) { length += (line.Point-at).Length; at=line.Point; }
            }
            if (figure.IsClosed) length += (figure.StartPoint-at).Length;
        }
        if (length <= 0) { completed?.Invoke(); return; }
        double dash = 1 + length/path.StrokeThickness;
        path.StrokeDashArray = new DoubleCollection { dash,dash };
        Motion.Tween(path,InkPath.StrokeDashOffsetProperty,dash,0,duration,delay,completed);
    }

    private void PlayCorrectionInk()
    {
        FinishCorrectionInk();
        var take = attempt;
        var line = activeLine;
        correctionLayout = Dispatcher.InvokeAsync(() =>
        {
            if (!Motion.Enabled || !IsTextbook || take != attempt || line != activeLine) return;
            var score = ScoreText.Value(CurrentSection?.Scores ?? take?.Scores);
            if (score.HasValue && ScoresPanel.IsVisible)
            {
                Motion.Tween(Total,CountedScoreProperty,0,score.Value,600);
                DrawStroke(TotalRing,300,600);
            }
            for (int i=0; i<paperLines.Count; i++)
            {
                if (i != activeLine && paperWordCount > 200) continue;
                var row = paperLines[i];
                var marked = reviewWords.Where(index => row.Section.Contains(index) && !markedPreviewWords[index].Missing).ToArray();
                double step = Math.Min(40,750d/Math.Max(1,marked.Length-1));
                for (int j=0; j<marked.Length; j++)
                {
                    int delay = (int)Math.Round(j*step);
                    if (i == activeLine && readerTokens.TryGetValue(marked[j],out var token)) token.AnimateWave(delay);
                    else if (previewHints.TryGetValue(marked[j],out var hint)) AnimatePreviewWave(row,hint.Link,delay);
                }
            }
        },DispatcherPriority.Loaded);
    }

    private void AnimatePreviewWave(PaperLine line,Hyperlink link,int delay)
    {
        if (!line.Preview.IsArrangeValid || link.Inlines.FirstInline is not Run run) return;
        // Keep the accessible inline and its exact text advances while the temporary pen traces it.
        var geometry = new StreamGeometry();
        using (var drawing=geometry.Open())
        {
            double baseline=line.Preview.FontFamily.Baseline*line.Preview.FontSize + 9;
            for (var start=run.ContentStart; start.CompareTo(run.ContentEnd)<0;)
            {
                var next=start.GetLineStartPosition(1);
                var stop=next != null && next.CompareTo(run.ContentEnd)<0 ? next : run.ContentEnd;
                if (stop.CompareTo(start)<=0) break;
                var first=start.GetCharacterRect(LogicalDirection.Forward);
                var last=stop.GetCharacterRect(LogicalDirection.Backward);
                if (!first.IsEmpty && !last.IsEmpty && last.Right>first.Left)
                    PaperWordButton.DrawWave(drawing,first.Left,last.Right,first.Top+baseline);
                start=stop;
            }
        }
        if (geometry.Bounds.IsEmpty) return;
        geometry.Freeze();
        Point offset = line.Preview.TranslatePoint(new Point(),line.PreviewInk);
        var path = new InkPath { Data=geometry, StrokeThickness=2, IsHitTestVisible=false,
            RenderTransform=new TranslateTransform(offset.X,offset.Y) };
        path.SetResourceReference(InkPath.StrokeProperty,"Feedback.ErrorMark");
        line.PreviewInk.Children.Add(path);
        link.TextDecorations = null;
        previewWaves.Add((line.PreviewInk,path,link));
        DrawStroke(path,250,delay,() =>
        {
            line.PreviewInk.Children.Remove(path);
            link.SetResourceReference(Inline.TextDecorationsProperty,"PaperPronunciationUnderline");
            previewWaves.Remove((line.PreviewInk,path,link));
        });
    }

    internal static string SentenceCase(string text)
    {
        string lower = text.ToLowerInvariant();
        string sentences = Regex.Replace(lower,@"(?:^|(?<=[.!?\n]))[\s""'“‘(]*[a-z]",m => m.Value.ToUpperInvariant());
        return Regex.Replace(sentences,@"\bi\b","I");
    }

    private static string DisplayTranscript(Attempt take)
    {
        string text = SentenceCase(take.Transcript);
        // The recogniser can omit punctuation. Capitalise known sentence spans without dropping any extra speech.
        var output = text.ToCharArray();
        int cursor=0;
        foreach (var section in take.Sections)
        {
            var part=section.Transcript.Trim();
            if (part.Length==0) continue;
            int index=text.IndexOf(part,cursor,StringComparison.OrdinalIgnoreCase);
            if (index<0) continue;
            SentenceCase(part).CopyTo(0,output,index,part.Length);
            cursor=index+part.Length;
        }
        return new string(output);
    }
}
