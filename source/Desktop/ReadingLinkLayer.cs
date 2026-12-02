using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using InkPath = System.Windows.Shapes.Path;

namespace ReadAloudStudio;

// Sits behind the active paragraph in its grid cell. The arcs never participate in word wrapping.
internal sealed class ReadingLinkLayer : Canvas
{
    private sealed record Join(PaperWordButton From, PaperWordButton To, Grid Mark);
    private sealed class LinkGlyph : TextBlock
    {
        protected override AutomationPeer? OnCreateAutomationPeer() => null;
    }
    private readonly List<Join> joins = [];
    private static readonly Geometry Arc = Geometry.Parse("M0,9 Q8,18 16,9");
    private bool pending;

    internal ReadingLinkLayer()
    {
        IsHitTestVisible = false;
    }

    internal void ClearLinks()
    {
        joins.Clear();
        Children.Clear();
    }

    internal void AddLink(PaperWordButton from, PaperWordButton to, bool linkingR)
    {
        var mark = new Grid { Width = 16, Height = 16, Visibility = Visibility.Hidden };
        var path = new InkPath { Data = Arc, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        path.SetResourceReference(InkPath.StrokeProperty, "Feedback.Good");
        mark.Children.Add(path);
        if (linkingR)
        {
            var r = new LinkGlyph { Text = "r", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
            r.SetResourceReference(TextBlock.FontFamilyProperty, "Font.IPA");
            r.SetResourceReference(TextBlock.ForegroundProperty, "Feedback.Good");
            mark.Children.Add(r);
        }
        joins.Add(new(from,to,mark));
        Children.Add(mark);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var result = base.ArrangeOverride(size);
        if (!pending && joins.Count > 0)
        {
            pending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Position));
        }
        return result;
    }

    private Point? WordEdge(PaperWordButton button, bool end)
    {
        if (button.Content is not TextBlock { IsArrangeValid: true } text || text.Inlines.FirstInline is not Run run ||
            text.Parent == null || button.FindCommonVisualAncestor(this) == null) return null;
        var first = run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        var edge = end ? run.ContentStart.GetPositionAtOffset(button.WordLength)?.GetCharacterRect(LogicalDirection.Backward) : first;
        if (first.IsEmpty || edge is not Rect rect || rect.IsEmpty) return null;
        double baseline = text.BaselineOffset;
        if (!double.IsFinite(baseline)) baseline = text.FontSize * text.FontFamily.Baseline;
        return text.TranslatePoint(new Point(end ? rect.Right : rect.Left, baseline + rect.Top - first.Top), this);
    }

    private void Position()
    {
        pending = false;
        foreach (var join in joins)
        {
            if (WordEdge(join.From,true) is Point left && WordEdge(join.To,false) is Point right &&
                Math.Abs(left.Y - right.Y) <= 2 && right.X >= left.X - 1)
            {
                double x = (left.X + right.X - join.Mark.Width) / 2, y = left.Y - 6;
                if (join.Mark.RenderTransform is not TranslateTransform offset || offset.X != x || offset.Y != y)
                    join.Mark.RenderTransform = new TranslateTransform(x,y);
                join.Mark.Visibility = Visibility.Visible;
            }
            else join.Mark.Visibility = Visibility.Hidden;
        }
    }
}
