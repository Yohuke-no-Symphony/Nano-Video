using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorRow : UserControl
{
    public InspectorRow(UiLabel title, Control value, UiLabel? tip = null)
    {
        var caption = new TextBlock
        {
            FontSize = 12, Foreground = Brush.Parse("#AEB6BC"),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        title.Bind(caption, TextBlock.TextProperty);
        (tip ?? title).Bind(caption, ToolTip.TipProperty);
        title.Bind(value, AutomationProperties.NameProperty);
        Grid.SetColumn(value, 1);
        Content = new Grid
        {
            ColumnDefinitions = new("0.42*,0.58*"), ColumnSpacing = 6, MinHeight = 20,
            Children = { caption, value }
        };
    }

    public InspectorRow(UiLabel title, UiLabel value) : this(title, Description(value))
    {
    }

    public static TextBlock Description(UiLabel value)
    {
        var label = new TextBlock
        {
            FontSize = 12, Foreground = Brush.Parse("#E1E5E7"),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        value.Bind(label, TextBlock.TextProperty);
        value.Bind(label, ToolTip.TipProperty);
        return label;
    }

    public static TextBox ColorValue(string text, bool allowAlpha = true) =>
        ColorEditing.ColorField.Create(text, allowAlpha);
}
