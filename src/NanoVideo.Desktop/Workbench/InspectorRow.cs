using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorRow : UserControl
{
    public InspectorRow(UiLabel title, Control value, UiLabel? tip = null, NumericDragLabel? drag = null, bool vector = false,
        int vectorWidth = 2)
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
            var fields = value as Grid;
            var axes = fields?.Children.FirstOrDefault() as VectorEditor;
            if (axes is not null)
            {
                fields!.RowDefinitions = new("Auto,Auto");
            }
            grid.SizeChanged += (_, e) =>
            {
                var dimensions = value is VectorEditor editor ? editor.Labels.Count : vectorWidth;
                var actions = axes is null ? 0 : fields!.Children.Where(child => child != axes && child.IsVisible)
                    .Sum(child => child.DesiredSize.Width);
                // 让关键帧、绑定、重置等按钮在窄检查器中移到标题行，避免输入框盖住可拖拽轴名。
                var minimum = dimensions * 62 + actions;
                var stack = value is AssetReferencePicker ? e.NewSize.Width < 250 :
                    (e.NewSize.Width - grid.ColumnSpacing) * .64 < minimum;
                var separate = axes is not null && actions > 0 && e.NewSize.Width < minimum;
                if (axes is not null)
                {
                    Grid.SetRow(axes, separate ? 1 : 0);
                    Grid.SetColumnSpan(axes, separate ? fields!.ColumnDefinitions.Count : 1);
                }
                caption.VerticalAlignment = separate ? VerticalAlignment.Top : VerticalAlignment.Center;
                caption.Margin = separate ? new Thickness(0, 5, actions + 6, 0) : default;
                Grid.SetColumnSpan(caption, stack ? 2 : 1);
                Grid.SetColumn(value, stack ? 0 : 1);
                Grid.SetColumnSpan(value, stack ? 2 : 1);
                Grid.SetRow(value, stack && !separate ? 1 : 0);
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
