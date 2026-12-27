using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Core.Graph;

namespace VisualMusic.Desktop.NodeEditor;

public sealed class GraphEditorView : UserControl
{
    private readonly GraphEditorViewModel editor = new();
    private readonly Button group;
    private readonly Button ungroup;
    private readonly Button duplicate;
    private readonly Button remove;
    private readonly Button scale;
    private readonly Button extract;
    private readonly TextBlock diagnostics = new()
    {
        Foreground = Brush.Parse("#FF9993"),
        FontSize = 12,
        Margin = new Thickness(10, 3),
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    public GraphEditorView()
    {
        Canvas = new(editor);
        scale = new() { Classes = { "flat" }, MinWidth = 48, Content = "100%" };
        scale.Click += (_, _) => Canvas.ZoomAt(new Rect(Canvas.Bounds.Size).Center, 1);
        ToolTip.SetTip(scale, "恢复到 100%");
        var fit = ActionButton("Fit", "居中显示全部节点 (F)", Canvas.Fit);
        duplicate = ActionButton("Copy", "复制所选节点与内部连线 (Ctrl/⌘ D)", editor.Duplicate);
        remove = ActionButton("Trash", "移除所选节点或连线 (Delete)", editor.Delete);
        group = ActionButton("Group", "封装、展开或折叠节点组 (Ctrl/⌘ G)", editor.ToggleGroup);
        ungroup = ActionButton("Ungroup", "保留节点和连线，解除节点组 (Ctrl/⌘ Shift G)", editor.Ungroup);
        var create = ActionButton("Graph", "新建透传子图", () => NewGraph?.Invoke(false));
        extract = ActionButton("Layers", "将所选节点提取为子图", () => NewGraph?.Invoke(true));
        var add = new Button
        {
            Content = WorkbenchIcon.Caption("Plus", "添加节点"),
            Classes = { "flat" }, Foreground = Brush.Parse("#73D8C1")
        };
        add.Click += (_, _) => Canvas.ShowPalette(add);
        ToolTip.SetTip(add, "右击画布也能打开节点库");
        StackPanel actions = new()
        {
            Spacing = 2,
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(5, 3),
            Children = { add, Divider(), group, ungroup, duplicate, remove, Divider(), create, extract, Divider(), fit, scale }
        };
        ScrollViewer strip = new()
        {
            Background = Brush.Parse("#202326"),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = actions
        };
        Grid.SetRow(Navigator, 1);
        Grid.SetRow(diagnostics, 2);
        Grid.SetRow(Canvas, 3);
        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
            Children = { strip, Navigator, diagnostics, Canvas }
        };

        editor.SelectionUpdated += Refresh;
        editor.GraphUpdated += Refresh;
        Canvas.ZoomChanged += () => scale.Content = $"{Canvas.Zoom:P0}";
        Refresh();
    }

    internal GraphCanvas Canvas { get; }
    internal GraphNavigator Navigator { get; } = new();
    internal event Action<bool>? NewGraph;
    internal Func<NodeGraph, bool>? AllowPaste
    {
        set => editor.AllowPaste = value;
    }
    public IReadOnlySet<Guid> SelectedIds => editor.Selected;

    public event Action<NodeGraph>? Edited
    {
        add => editor.Edited += value;
        remove => editor.Edited -= value;
    }

    public event Action<Guid?>? SelectionChanged
    {
        add => editor.SelectionChanged += value;
        remove => editor.SelectionChanged -= value;
    }

    public event Action<Guid>? EditSourceRequested
    {
        add => Canvas.EditSourceRequested += value;
        remove => Canvas.EditSourceRequested -= value;
    }

    public void SetGraph(NodeGraph graph)
    {
        editor.SetGraph(graph);
    }

    internal void ClearSelection() => editor.Select([]);

    internal void SelectNode(Guid id) => editor.Select([id]);

    internal void RestoreSelection(IEnumerable<Guid> ids) => editor.Select(ids.Intersect(editor.Graph.Nodes.Select(n => n.Id)));

    public void AddNode(string kind)
    {
        Canvas.AddNode(kind);
    }

    private static Border Divider() => new()
    {
        Background = Brush.Parse("#41454A"), Width = 1, Height = 15, Margin = new(4, 0)
    };

    private Button ActionButton(string icon, string tip, Action action) => WorkbenchIcon.Button(icon, tip, () =>
    {
        action();
        Canvas.Focus();
    });

    private void Refresh()
    {
        var inGroup = editor.CurrentGroup.HasValue;
        ToolTip.SetTip(group, (inGroup ? editor.IsCollapsed ? "展开" : "折叠" : "封装") + "节点组 (Ctrl/⌘ G)");
        group.IsEnabled = inGroup || editor.Selected.Count > 1;
        ungroup.IsEnabled = inGroup;
        duplicate.IsEnabled = editor.Selected.Count != 0;
        extract.IsEnabled = duplicate.IsEnabled && !editor.Graph.Nodes.Any(n =>
            editor.Selected.Contains(n.Id) && n.Kind is "Output" or "GraphInput" or "GraphOutput");
        remove.IsEnabled = duplicate.IsEnabled || editor.SelectedWire is not null;
        diagnostics.IsVisible = editor.Inspection.Errors.Count != 0;
        diagnostics.Text = editor.Inspection.Errors.FirstOrDefault();
        ToolTip.SetTip(diagnostics, diagnostics.IsVisible ? string.Join(Environment.NewLine, editor.Inspection.Errors) : null);
    }
}
