using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InkPath = System.Windows.Shapes.Path;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private Dictionary<int,string> HandNotesFor(ReadingSection section)
    {
        if (attempt == null || !section.Reliable) return [];
        return attempt.Words.Skip(section.FirstWord).Take(section.WordCount)
            .Where(w => w.NeedsReview && w.Candidate is { Heard.Length: >0 } phone && phone.Heard.All(char.IsAsciiLetter))
            .OrderByDescending(w => w.ReviewPriority).ThenBy(w => w.Index).Take(2)
            .ToDictionary(w => w.Index,w => w.Candidate!.Heard+"?");
    }

    private FrameworkElement CreateMarginScore(ReadingSection section) =>
        MarginScore(section, attempt != null, section.Status is not ("pending" or "unscored") &&
            (practiceSections.Count == 0 || section.Status.Length != 0 || section.Reasons.Count != 0 || section.CanPlay));

    internal static FrameworkElement MarginScore(ReadingSection section, bool assessed, bool showUnreliable, string format = "0")
    {
        var score = new TextBlock { FontWeight=FontWeights.Bold };
        score.SetResourceReference(TextBlock.FontFamilyProperty,"Font.Hand");
        score.SetResourceReference(TextBlock.FontSizeProperty,"FontSize.MarginScore");
        double? total = ScoreText.Value(section.Scores);
        if (assessed && section.Reliable && total.HasValue)
        {
            score.Text = total.Value.ToString(format);
            score.SetResourceReference(TextBlock.ForegroundProperty,ScoreText.Ink(total));
            if (total >= 80)
            {
                var check = new InkPath { Width=12, Height=12, Stretch=Stretch.Uniform, StrokeThickness=2,
                    StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,
                    VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(2,0,0,0), IsHitTestVisible=false };
                check.SetResourceReference(InkPath.DataProperty,"PaperScoreCheck");
                check.SetResourceReference(InkPath.StrokeProperty,"Feedback.Good");
                return new StackPanel { Orientation=Orientation.Horizontal, Children={ score,check } };
            }
        }
        else if (assessed && !section.Reliable && showUnreliable)
        {
            score.Text = "?";
            score.ToolTip = section.Reasons.Count > 0 ? Reasons(section.Reasons) :
                Tr(section.Status switch { "missing" => "PossibleSkip", "unlocated" => "NotLocated", _ => "NeedsReview" });
            score.SetResourceReference(TextBlock.ForegroundProperty,"Feedback.Review");
        }
        return score;
    }

    private PaperWordButton? connectorWord;
    private (Point Start, double Rail, Point End)? connectorEnds;

    private void TrackFeedbackConnector()
    {
        if (AnnotationLayer == null) return;
        readerTokens.TryGetValue(word,out var token);
        var next = IsTextbook && widePractice && attempt != null &&
            token is { PronunciationIssue:true } or { Omission:true } ? token : null;
        if (ReferenceEquals(next,connectorWord)) return;

        if (connectorWord != null)
        {
            connectorWord.InkPositionChanged -= RepositionConnector;
            PracticePage.LayoutUpdated -= RepositionConnector;
        }
        connectorWord = next;
        if (next != null)
        {
            // The WPF layout pass includes scroll offsets, reflow, DPI changes and expander heights.
            next.InkPositionChanged += RepositionConnector;
            PracticePage.LayoutUpdated += RepositionConnector;
        }
        RepositionConnector(this,EventArgs.Empty);
    }

    private static Rect BoundsIn(FrameworkElement element, UIElement relative) =>
        new(element.TranslatePoint(new Point(),relative),element.RenderSize);

    private void RepositionConnector(object? sender, EventArgs e)
    {
        var token = connectorWord;
        if (token != null && token.IsArrangeValid && token.IsDescendantOf(PaperScroll) &&
            FeedbackCard.Visibility == Visibility.Visible && FeedbackCard.IsArrangeValid &&
            PaperScroll.Template?.FindName("PART_ScrollContentPresenter",PaperScroll) is ScrollContentPresenter paper &&
            MarginScroll.Template?.FindName("PART_ScrollContentPresenter",MarginScroll) is ScrollContentPresenter margin &&
            token.VisibleAnchor(BoundsIn(paper,token)) is Point anchor)
        {
            var card = BoundsIn(FeedbackCard,AnnotationLayer);
            var visible = Rect.Intersect(card,BoundsIn(margin,AnnotationLayer));
            if (!visible.IsEmpty && visible.Height>=2 && card.Left>=visible.Left-.5)
            {
                var start = token.TranslatePoint(anchor,AnnotationLayer);
                var end = new Point(card.Left,Math.Clamp(card.Top+30,visible.Top+1,visible.Bottom-1));
                double rail = Math.Min(start.Y+5,BoundsIn(paper,AnnotationLayer).Bottom-1);
                if (connectorEnds == (start,rail,end)) return;
                connectorEnds = (start,rail,end);
                var geometry = new StreamGeometry();
                double gutter = end.X-16;
                using (var path = geometry.Open())
                {
                    path.BeginFigure(start,false,false);
                    path.QuadraticBezierTo(new Point(start.X+3.5,rail),new Point(start.X+8,rail),true,true);
                    path.LineTo(new Point(gutter-6,rail),true,true);
                    path.BezierTo(new Point(gutter+6,rail),new Point(gutter-6,end.Y),end,true,true);
                }
                geometry.Freeze();
                FeedbackConnector.Data = geometry;
                FeedbackConnector.Visibility = Visibility.Visible;
                return;
            }
        }
        connectorEnds = null;
        FeedbackConnector.Visibility = Visibility.Hidden;
    }
}
