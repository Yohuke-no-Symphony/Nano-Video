using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Metadata;

namespace NanoVideo.Desktop.Workbench;

public sealed partial class InspectorRow : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<InspectorRow, string>(nameof(Title), "");
    public static readonly StyledProperty<Control?> EditorProperty =
        AvaloniaProperty.Register<InspectorRow, Control?>(nameof(Editor));
    public static readonly StyledProperty<double> MinimumInlineWidthProperty =
        AvaloniaProperty.Register<InspectorRow, double>(nameof(MinimumInlineWidth), 210, validate: value => double.IsFinite(value) && value >= 0);
    public static readonly StyledProperty<double> MinimumEditorWidthProperty =
        AvaloniaProperty.Register<InspectorRow, double>(nameof(MinimumEditorWidth), validate: value => double.IsFinite(value) && value >= 0);

    private TextBlock caption;
    private readonly bool stacked;
    private bool bound;
    private Button? variableAction;
    private VectorEditor? axes;
    private Control? editor;
    private ScalarEditor[] scalars = [];
    private ScalarEditor? dragEditor;
    private readonly UiLabel? captionTip;

    static InspectorRow()
    {
        AffectsMeasure<InspectorRow>(MinimumEditorWidthProperty, MinimumInlineWidthProperty);
    }

    public double MinimumInlineWidth
    {
        get => GetValue(MinimumInlineWidthProperty);
        set => SetValue(MinimumInlineWidthProperty, value);
    }

    public double MinimumEditorWidth
    {
        get => GetValue(MinimumEditorWidthProperty);
        set => SetValue(MinimumEditorWidthProperty, value);
    }

    public InspectorRow()
    {
        InitializeComponent();
        caption = Caption;
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? TitleKey
    {
        get;
        init
        {
            field = value;
            if (value is not null)
            {
                // Inspector templates can be queried before they have a resource parent.
                UiLanguage.Bind(this, TitleProperty, value);
            }
        }
    }

    [Content]
    public Control? Editor
    {
        get => GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EditorProperty)
        {
            if (change.OldValue is Panel previous and not (VectorEditor or ScalarEditor))
            {
                previous.Children.CollectionChanged -= EditorChildrenChanged;
            }
            if (editor is not null)
            {
                Fields.Children.Remove(editor);
            }
            editor = Editor;
            axes = editor as VectorEditor ?? (editor as Grid)?.Children.FirstOrDefault() as VectorEditor;
            if (editor is not null)
            {
                Grid.SetColumn(editor, 1);
                Fields.Children.Add(editor);
                Describe(editor);
                if (editor is Panel panel and not (VectorEditor or ScalarEditor))
                {
                    // XAML may assign the wrapper before creating its numeric children.
                    panel.Children.CollectionChanged += EditorChildrenChanged;
                }
            }
            ObserveScalars();
        }
        else if (change.Property == TitleProperty && Editor is { } input)
        {
            Describe(input);
            RefreshDragCaption();
        }
    }

    private void EditorChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e) => ObserveScalars();

    private void ObserveScalars()
    {
        foreach (var scalar in scalars)
        {
            scalar.PropertyChanged -= ScalarChanged;
        }
        scalars = Editor switch
        {
            ScalarEditor field => [field],
            Panel panel when panel is not VectorEditor => [.. panel.Children.OfType<ScalarEditor>()],
            _ => []
        };
        foreach (var scalar in scalars)
        {
            scalar.PropertyChanged += ScalarChanged;
        }
        RefreshDragCaption();
    }

    private void ScalarChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            RefreshDragCaption();
        }
    }

    private void RefreshDragCaption()
    {
        // A shared title must not adjust an arbitrary axis when multiple fields are visible.
        ScalarEditor? target = null;
        if (!bound && !string.IsNullOrWhiteSpace(Title))
        {
            foreach (var scalar in scalars)
            {
                if (scalar.IsVisible)
                {
                    if (target is not null)
                    {
                        target = null;
                        break;
                    }
                    target = scalar;
                }
            }
        }
        if (dragEditor == target)
        {
            return;
        }
        if (dragEditor is { } previous)
        {
            previous.DragCaption = null;
            previous.Drag.ClearValue(TextBlock.TextProperty);
            previous.Drag.ClearValue(ToolTip.TipProperty);
        }
        dragEditor = target;
        caption = Caption;
        if (target is not null)
        {
            caption = target.DragCaption = target.Drag;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            caption[!TextBlock.TextProperty] = this[!TitleProperty];
            if (captionTip is { } tip)
            {
                tip.Bind(caption, ToolTip.TipProperty);
            }
            else
            {
                caption[!ToolTip.TipProperty] = this[!TitleProperty];
            }
        }
        Fields.Children[0] = caption;
    }

    private void Describe(Control input)
    {
        AutomationProperties.SetName(input, Title);
        if (input is InspectorEntry entry)
        {
            AutomationProperties.SetName(entry.Input, Title);
        }
    }

    internal InspectorRow(UiLabel title, Control value, UiLabel? tip = null, NumericDragLabel? drag = null, bool vector = false,
        int vectorWidth = 2, double minimumEditorWidth = 0, bool stacked = false) : this()
    {
        this.stacked = stacked;
        captionTip = tip;
        title.Bind(this, TitleProperty);
        if (drag is not null)
        {
            caption = drag;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            title.Bind(caption, TextBlock.TextProperty);
            Fields.Children[0] = caption;
        }
        (tip ?? title).Bind(caption, ToolTip.TipProperty);
        Editor = value;
        MinimumEditorWidth = minimumEditorWidth > 0 ? minimumEditorWidth : vector ? vectorWidth * 62 : 0;
    }

    internal NumericDragLabel EnableDrag(TextBox input, double step)
    {
        var label = new NumericDragLabel(input, step) { TextTrimming = TextTrimming.CharacterEllipsis };
        if (input is VideoTimeDrawer drawer)
        {
            drawer.Drag = label;
            MinimumEditorWidth = 126;
        }
        label[!TextBlock.TextProperty] = this[!TitleProperty];
        label[!ToolTip.TipProperty] = this[!TitleProperty];
        caption = label;
        Fields.Children[0] = label;
        return label;
    }

    internal void VariableAction(Button action, Control? boundValue)
    {
        variableAction = action;
        action.HorizontalAlignment = HorizontalAlignment.Right;
        action.VerticalAlignment = VerticalAlignment.Center;
        action.MinWidth = 20;
        action.MinHeight = 20;
        action.Padding = new(1);
        Fields.Children.Add(action);
        if (boundValue is not null)
        {
            bound = true;
            Fields.Children.Remove(editor!);
            if (caption is NumericDragLabel)
            {
                caption.IsEnabled = false;
            }
            editor = boundValue;
            Grid.SetColumn(editor, 1);
            Fields.Children.Add(editor);
        }
        else
        {
            void Refresh() => action.IsVisible = IsPointerOver || IsKeyboardFocusWithin;
            PointerEntered += (_, _) => Refresh();
            PointerExited += (_, _) => Refresh();
            GotFocus += (_, _) => Refresh();
            LostFocus += (_, _) => Refresh();
            Refresh();
        }
    }

    // The optional reset button shares editor space with other actions and must preserve the label column width.
    internal void AddAction(Control action)
    {
        if (bound || Editor is not { } value)
        {
            return;
        }
        if (editor is not Grid fields || editor is VectorEditor or ScalarEditor)
        {
            Fields.Children.Remove(value);
            Grid.SetColumn(value, 0);
            fields = WorkbenchTemplates.Field(value);
            Grid.SetColumn(fields, 1);
            Fields.Children.Add(fields);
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
        if (Editor is not { } value || editor is null)
        {
            return base.MeasureOverride(availableSize);
        }
        var width = availableSize.Width;
        var minimum = MinimumEditorWidth;
        var actionWidth = variableAction?.IsVisible == true ? 22 : 0;
        var margin = new Thickness(0, 0, actionWidth, 0);
        var fields = editor as Grid;
        var input = fields?.Children.FirstOrDefault();
        if (double.IsFinite(width) && (stacked || editor != value || minimum > 0 || axes is not null ||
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
            var stack = stacked || width < MinimumInlineWidth || (width - Fields.ColumnSpacing) * .70 < required;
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
            if (shareTitle)
            {
                margin = new Thickness(0, 5, actions + Fields.ColumnSpacing + actionWidth, 0);
            }
            if (variableAction is not null)
            {
                Grid.SetColumnSpan(variableAction, stack && !shareTitle ? 2 : 1);
            }
            Grid.SetColumnSpan(caption, stack ? 2 : 1);
            Grid.SetColumn(editor, stack ? 0 : 1);
            Grid.SetColumnSpan(editor, stack ? 2 : 1);
            Grid.SetRow(editor, stack && !shareTitle ? 1 : 0);
        }
        caption.Margin = margin;
        return base.MeasureOverride(availableSize);
    }

    internal InspectorRow(UiLabel title, UiLabel value) : this(title, Description(value))
    {
    }

    internal static TextBlock Description(UiLabel value)
    {
        var label = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("WorkbenchText"));
        value.Bind(label, TextBlock.TextProperty);
        value.Bind(label, ToolTip.TipProperty);
        return label;
    }

    public static TextBox ColorValue(string text, bool allowAlpha = true) =>
        ColorEditing.ColorField.Create(text, allowAlpha);
}
