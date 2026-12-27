using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VisualMusic.Desktop.CodeEditing;

internal static class CodeUi
{
    internal static readonly IBrush Background = Brush.Parse("#1B1D20");
    internal static readonly IBrush Surface = Brush.Parse("#242629");
    internal static readonly IBrush Border = Brush.Parse("#34373B");
    internal static readonly IBrush Text = Brush.Parse("#E1E5E7");
    internal static readonly IBrush Muted = Brush.Parse("#ABB4B9");
    internal static readonly IBrush Accent = Brush.Parse("#73D8C1");
    internal static readonly IBrush Error = Brush.Parse("#FF948D");

    internal static Button Button(string text, bool primary = false)
    {
        return new()
        {
            Content = text, FontSize = 12, Height = 26, MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = primary ? Accent : Border, Foreground = primary ? Background : Text,
            Padding = new Thickness(9, 0), CornerRadius = new(4)
        };
    }

    internal static TextBlock Label(string text, IBrush? foreground = null) => new()
    {
        Text = text, FontSize = 12, Foreground = foreground ?? Muted, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    internal static T At<T>(T control, int column = 0, int row = 0) where T : Control
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        return control;
    }
}
