using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VisualMusic.Desktop.Workbench;

internal sealed class InspectorRow : UserControl
{
    public InspectorRow(string title, Control value, string? tip = null)
    {
        var caption = new TextBlock
        {
            Text = title, FontSize = 12, Foreground = Brush.Parse("#AEB6BC"),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTip.SetTip(caption, tip ?? title);
        AutomationProperties.SetName(value, title);
        Grid.SetColumn(value, 1);
        Content = new Grid
        {
            ColumnDefinitions = new("0.42*,0.58*"), ColumnSpacing = 6, MinHeight = 20,
            Children = { caption, value }
        };
    }

    public InspectorRow(string title, string value) : this(title, Description(value))
    {
    }

    public static TextBlock Description(string value)
    {
        var label = new TextBlock
        {
            Text = value, FontSize = 12, Foreground = Brush.Parse("#E1E5E7"),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTip.SetTip(label, value);
        return label;
    }

    public static TextBox ColorValue(string text, bool allowAlpha = true) =>
        ColorEditing.ColorField.Create(text, allowAlpha);
}
