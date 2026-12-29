using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorRow : UserControl
{
    public InspectorRow(UiLabel title, Control value, UiLabel? tip = null, NumericDragLabel? drag = null, bool vector = false)
    {
        var caption = drag ?? new TextBlock();
        caption.FontSize = 12;
        caption.Foreground = Brush.Parse("#AEB6BC");
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Bind(caption, TextBlock.TextProperty);
        (tip ?? title).Bind(caption, ToolTip.TipProperty);
        title.Bind(value, AutomationProperties.NameProperty);
        Grid.SetColumn(value, 1);
        var grid = new Grid
        {
            ColumnDefinitions = new("0.36*,0.64*"), ColumnSpacing = 6, MinHeight = 20,
            Children = { caption, value }
        };
        Content = grid;
        if (vector || value is VectorEditor or AssetReferencePicker)
        {
            grid.RowDefinitions = new("Auto,Auto");
            grid.SizeChanged += (_, e) =>
            {
                var stack = e.NewSize.Width < (value is AssetReferencePicker ? 250 : 230);
                Grid.SetColumnSpan(caption, stack ? 2 : 1);
                Grid.SetColumn(value, stack ? 0 : 1);
                Grid.SetColumnSpan(value, stack ? 2 : 1);
                Grid.SetRow(value, stack ? 1 : 0);
            };
        }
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
