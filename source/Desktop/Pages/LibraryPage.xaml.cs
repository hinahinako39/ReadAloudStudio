using System.Windows;
using System.Windows.Controls;

namespace ReadAloudStudio.Pages;

public partial class LibraryPage : UserControl
{
    public LibraryPage() => InitializeComponent();

    public event RoutedEventHandler? EditTextRequested;

    private void EditTextClick(object sender, RoutedEventArgs e) => EditTextRequested?.Invoke(this, e);
}
