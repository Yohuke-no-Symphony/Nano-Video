using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorRow : UserControl
{
    private const double GAP = 6;
    private readonly TextBlock caption;
    private readonly Grid grid;
    private readonly Control value;
    private readonly double minimum;
    private readonly VectorEditor? axes;
    private Control editor;

    public InspectorRow(UiLabel title, Control value, UiLabel? tip = null, NumericDragLabel? drag = null, bool vector = false,
        int vectorWidth = 2, double minimumEditorWidth = 0)
    {
        this.value = editor = value;
        caption = drag ?? new TextBlock();
        caption.FontSize = 12;
        caption.Foreground = Brush.Parse("#AEB6BC");
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Bind(caption, TextBlock.TextProperty);
        (tip ?? title).Bind(caption, ToolTip.TipProperty);
        title.Bind(value, AutomationProperties.NameProperty);
        Grid.SetColumn(value, 1);
        grid = new Grid
        {
            ColumnDefinitions = new("30*,70*"),
            RowDefinitions = new("Auto,Auto"), ColumnSpacing = GAP, MinHeight = 20,
            Children = { caption, value }
        };
        Content = grid;
        axes = value as VectorEditor ?? (value as Grid)?.Children.FirstOrDefault() as VectorEditor;
        minimum = minimumEditorWidth > 0 ? minimumEditorWidth : vector ? vectorWidth * 62 : 0;
    }

    // The optional reset button shares editor space with other actions and must preserve the label column width.
    internal void AddAction(Control action)
    {
        if (editor is not Grid fields || editor is VectorEditor)
        {
            grid.Children.Remove(value);
            Grid.SetColumn(value, 0);
            fields = new Grid { ColumnDefinitions = new("*"), Children = { value } };
            Grid.SetColumn(fields, 1);
            grid.Children.Add(fields);
            editor = fields;
        }
        InsertAction(fields, action);
    }

    internal static void InsertAction(Grid fields, Control action)
    {
        // Keep the keyframe button at the far right.
        fields.ColumnDefinitions.Insert(1, new(GridLength.Auto));
        foreach (var child in fields.Children)
        {
            var column = Grid.GetColumn(child);
            if (column > 0)
            {
                Grid.SetColumn(child, column + 1);
            }
        }
        Grid.SetColumn(action, 1);
        fields.Children.Add(action);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width;
        var fields = editor as Grid;
        var input = fields?.Children.FirstOrDefault();
        if (double.IsFinite(width) && (editor != value || minimum > 0 || axes is not null ||
            value is AssetReferencePicker or TextBox or ComboBox || input is TextBox or TextBlock or AssetReferencePicker))
        {
            var actions = 0d;
            if (fields is not null && fields != axes)
            {
                // Measure the action area first. It may be a grid with multiple buttons, gaps and changing visibility.
                foreach (var child in fields.Children)
                {
                    var column = Grid.GetColumn(child);
                    if (child != input && child.IsVisible && column > 0 &&
                        column < fields.ColumnDefinitions.Count && !fields.ColumnDefinitions[column].Width.IsAbsolute)
                    {
                        child.Measure(Size.Infinity);
                        actions += child.DesiredSize.Width;
                    }
                }
                for (var i = 1; i < fields.ColumnDefinitions.Count; i++)
                {
                    var column = fields.ColumnDefinitions[i].Width;
                    actions += fields.ColumnSpacing + (column.IsAbsolute ? column.Value : 0);
                }
            }
            var required = (axes?.MinimumLineWidth ?? Math.Max(minimum, input?.MinWidth ?? 0)) + actions;
            var stack = width < 210 || (width - GAP) * .70 < required;
            var separate = actions > 0 && width < required;
            if (input is not null && fields is not null && fields != axes && (separate || fields.RowDefinitions.Count == 2))
            {
                if (fields.RowDefinitions.Count == 0)
                {
                    fields.RowDefinitions = new("Auto,Auto");
                }
                Grid.SetRow(input, separate ? 1 : 0);
                Grid.SetColumnSpan(input, separate ? fields.ColumnDefinitions.Count : 1);
            }
            axes?.StackAxes(width < axes.MinimumLineWidth);
            var shareTitle = separate && width >= actions + 60;
            caption.VerticalAlignment = shareTitle ? VerticalAlignment.Top : VerticalAlignment.Center;
            caption.Margin = shareTitle ? new Thickness(0, 5, actions + GAP, 0) : default;
            Grid.SetColumnSpan(caption, stack ? 2 : 1);
            Grid.SetColumn(editor, stack ? 0 : 1);
            Grid.SetColumnSpan(editor, stack ? 2 : 1);
            Grid.SetRow(editor, stack && !shareTitle ? 1 : 0);
        }
        return base.MeasureOverride(availableSize);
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
