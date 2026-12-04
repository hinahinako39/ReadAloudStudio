using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ReadAloudStudio;

// Only the note participates in hit testing. The reading page and its actual recorder remain usable.
internal sealed class GuideNoteAdorner : Adorner
{
    private readonly FrameworkElement target;
    private readonly Grid note = new();
    private readonly Border paper;
    private readonly Polygon pointer;
    private readonly VisualCollection children;
    private readonly AdornerLayer layer;
    private Rect anchor = Rect.Empty;
    private Size hostSize;
    internal Button? Next { get; }
    internal Button Skip { get; }

    internal GuideNoteAdorner(FrameworkElement host, FrameworkElement target, string messageKey,
        string? nextKey, Action advance, Action skip, AdornerLayer layer) : base(host)
    {
        this.layer=layer; this.target=target;
        children=new VisualCollection(this){note};
        note.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Auto)});
        note.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Auto)});
        note.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Auto)});
        var stack=new StackPanel();
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Black,FontSize=15};
        message.SetResourceReference(TextBlock.TextProperty,"Ui."+messageKey);
        stack.Children.Add(message);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,7,0,0)};
        Skip=new Button{BorderThickness=new Thickness(0),Foreground=Brushes.Black,Background=Brushes.Transparent};
        Skip.SetResourceReference(ContentControl.ContentProperty,"Ui.GuideSkip");
        Skip.Click+=(_,_)=>skip(); buttons.Children.Add(Skip);
        if (nextKey!=null)
        {
            Next=new Button{Margin=new Thickness(6,0,0,0)};
            Next.SetResourceReference(ContentControl.ContentProperty,"Ui."+nextKey);
            Next.Click+=(_,_)=>advance(); buttons.Children.Add(Next);
        }
        stack.Children.Add(buttons);
        paper=new Border{BorderBrush=Brushes.Black,BorderThickness=new Thickness(1.5),CornerRadius=new CornerRadius(10),
            Padding=new Thickness(14,11,14,9),Child=stack};
        paper.SetResourceReference(Border.BackgroundProperty,"Brand.Highlight");
        Grid.SetRow(paper,1); note.Children.Add(paper);
        pointer=new Polygon{Width=18,Height=10,HorizontalAlignment=HorizontalAlignment.Left,Stroke=Brushes.Black,StrokeThickness=1.5,
            IsHitTestVisible=false,StrokeLineJoin=PenLineJoin.Round};
        pointer.SetResourceReference(Shape.FillProperty,"Brand.Highlight");
        note.Children.Add(pointer);
        layer.Add(this); host.LayoutUpdated+=UpdateAnchor; UpdateAnchor(null,EventArgs.Empty);
    }

    internal void Remove()
    {
        ((FrameworkElement)AdornedElement).LayoutUpdated-=UpdateAnchor;
        layer.Remove(this);
    }
    protected override int VisualChildrenCount => children.Count;
    protected override Visual GetVisualChild(int index) => children[index];
    protected override HitTestResult? HitTestCore(PointHitTestParameters args) => null;

    private void UpdateAnchor(object? sender,EventArgs args)
    {
        var host=(FrameworkElement)AdornedElement;
        if (!target.IsVisible || !host.IsAncestorOf(target)) return;
        var bounds=target.TransformToAncestor(host).TransformBounds(new Rect(target.RenderSize));
        if (bounds==anchor && hostSize==host.RenderSize) return;
        anchor=bounds; hostSize=host.RenderSize;
        InvalidateMeasure();
    }
    protected override Size MeasureOverride(Size available)
    {
        note.Width=Math.Clamp(available.Width-24,1,330);
        note.Measure(new Size(note.Width,double.PositiveInfinity));
        return available;
    }
    protected override Size ArrangeOverride(Size size)
    {
        if (anchor.IsEmpty) return size;
        double height=note.DesiredSize.Height,width=note.Width;
        bool below=anchor.Bottom+height+6 <= size.Height || anchor.Top<height;
        int row=below?0:2;
        if(Grid.GetRow(pointer)!=row || pointer.Points.Count==0)
        {
            Grid.SetRow(pointer,row);
            pointer.Points=below?new([new Point(0,10),new Point(9,1),new Point(18,10)]):
                new([new Point(0,0),new Point(9,9),new Point(18,0)]);
        }
        double centre=anchor.Left+anchor.Width*.5;
        double x=Math.Clamp(centre-width*.5,8,Math.Max(8,size.Width-width-8));
        double y=Math.Clamp(below?anchor.Bottom+3:anchor.Top-height-3,6,Math.Max(6,size.Height-height-6));
        var margin=new Thickness(Math.Clamp(centre-x-9,12,Math.Max(12,width-30)),0,0,0);
        if(pointer.Margin!=margin)pointer.Margin=margin;
        note.Arrange(new Rect(x,y,width,height));
        return size;
    }
}
