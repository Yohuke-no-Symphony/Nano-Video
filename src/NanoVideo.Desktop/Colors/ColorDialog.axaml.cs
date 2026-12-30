using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ColorEditing;

internal sealed partial class ColorDialog : Window
{
    public ColorDialog()
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        Palette.ItemsSource = new[]
        {
            "#FFFFFF", "#ABB4B9", "#242629", "#000000", "#FF615D", "#FFAA62", "#FFDA75", "#BBEC6D",
            "#65D588", "#73D8C1", "#6CD8FF", "#6095FF", "#A88CFF", "#D78BFF", "#FF76BB", "#FF407C"
        };
        Opened += (_, _) =>
        {
            HexBox.Focus();
            HexBox.SelectAll();
        };
    }

    private ColorDraft Draft => (ColorDraft)DataContext!;

    private void Restore(object? sender, RoutedEventArgs e) => Draft.Restore();
    private void Cancel(object? sender, RoutedEventArgs e) => Close();
    private void Accept(object? sender, RoutedEventArgs e) => Close(Draft.Result);

    private void SelectSwatch(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: string hex })
        {
            Draft.SelectSwatch(Color.Parse(hex));
        }
    }
}
