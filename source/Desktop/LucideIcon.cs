using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReadAloudStudio;

public sealed class LucideIcon : Control
{
    // Buttons keep their command/Tag and expose the drawing separately to their template.
    public static readonly DependencyProperty DataProperty = DependencyProperty.RegisterAttached(
        "Data", typeof(Geometry), typeof(LucideIcon), new FrameworkPropertyMetadata(null));

    public Geometry? Data { get => GetData(this); set => SetData(this,value); }
    public static Geometry? GetData(DependencyObject element) => (Geometry?)element.GetValue(DataProperty);
    public static void SetData(DependencyObject element, Geometry? value) => element.SetValue(DataProperty,value);
}
