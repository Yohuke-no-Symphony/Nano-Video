using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Core.Graph;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

public sealed class GraphEditorView : UserControl
{
    private readonly GraphEditorViewModel editor = new();
    private readonly Button group;
    private readonly Button ungroup;
    private readonly Button duplicate;
    private readonly Button remove;
    private readonly Button scale;
    private readonly Button extract;
    private readonly Button users;
    private readonly ComboBox stages = new()
    {
        Name = "ShaderStageFilter", MinWidth = 96, IsVisible = false, VerticalAlignment = VerticalAlignment.Center
    };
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
        foreach (var key in new[] { "ShaderStageAll", "ShaderStageVertex", "ShaderStagePixel", "ShaderStageCompute", "GraphOutput" })
        {
            var item = new ComboBoxItem();
            UiLanguage.Bind(item, ContentControl.ContentProperty, key);
            stages.Items.Add(item);
        }
        UiLanguage.Bind(stages, ToolTip.TipProperty, "ShaderStageFilter");
        stages.SelectedIndex = 0;
        stages.SelectionChanged += (_, _) =>
        {
            Canvas.ShaderStage = stages.SelectedIndex switch
            {
                1 => ShaderGraphStage.Vertex,
                2 => ShaderGraphStage.Pixel,
                3 => ShaderGraphStage.Compute,
                4 => ShaderGraphStage.Subgraph,
                _ => null
            };
            UpdateInputTypes();
            RefreshBlackboard();
        };
        var toggle = new ToggleButton
        {
            Name = "BlackboardToggle", Content = WorkbenchIcon.Caption("Properties", "Blackboard"),
            Classes = { "flat" }, IsChecked = false
        };
        UiLanguage.Bind(toggle, ToolTip.TipProperty, "Blackboard");
        toggle.IsCheckedChanged += (_, _) => Blackboard.IsVisible = toggle.IsChecked == true;
        Blackboard.AddRequested += AddInput;
        Blackboard.ReadRequested += AddReader;
        Blackboard.RemoveRequested += editor.RemoveInput;
        Blackboard.MoveRequested += editor.MoveInput;
        scale = new() { Classes = { "flat" }, MinWidth = 48, Content = "100%" };
        scale.Click += (_, _) => Canvas.ZoomAt(new Rect(Canvas.Bounds.Size).Center, 1);
        UiLanguage.Bind(scale, ToolTip.TipProperty, "GraphResetZoom");
        var fit = ActionButton("Fit", "FitNodes", Canvas.Fit);
        duplicate = ActionButton("Copy", "CopyNodes", editor.Duplicate);
        remove = ActionButton("Trash", "RemoveNodes", editor.Delete);
        group = ActionButton("Group", "GroupNodes", editor.ToggleGroup);
        ungroup = ActionButton("Ungroup", "UngroupNodes", editor.Ungroup);
        var createEffect = ActionButton("Effect", "LayerEffectCreate", () => NewLayerEffect?.Invoke());
        createEffect.Name = "LayerEffectCreate";
        users = ActionButton("Link", "LayerEffectUsers", () => ShowInstances?.Invoke());
        users.Name = "LayerEffectUsers";
        extract = ActionButton("Graph", "ExtractGraph", () => ExtractRequested?.Invoke());
        var add = new Button
        {
            Content = WorkbenchIcon.Caption("Plus", "AddNode"),
            Classes = { "flat" }, Foreground = Brush.Parse("#73D8C1")
        };
        add.Click += (_, _) => Canvas.ShowPalette(add);
        UiLanguage.Bind(add, ToolTip.TipProperty, "GraphPaletteTip");
        StackPanel actions = new()
        {
            Spacing = 2,
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(5, 3),
            Children = { toggle, stages, add, Divider(), group, ungroup, duplicate, remove, Divider(), createEffect, extract, users, Divider(), fit, scale }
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
        var surface = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { Blackboard, Canvas } };
        Grid.SetColumn(Canvas, 1);
        Grid.SetRow(surface, 3);
        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
            Children = { strip, Navigator, diagnostics, surface }
        };

        editor.SelectionUpdated += Refresh;
        editor.GraphUpdated += Refresh;
        editor.GraphUpdated += RefreshBlackboard;
        Canvas.ZoomChanged += () => scale.Content = $"{Canvas.Zoom:P0}";
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += RefreshLanguage;
            RefreshLanguage();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= RefreshLanguage;
        Refresh();
    }

    internal GraphBlackboardView Blackboard { get; } = new() { Width = 256, IsVisible = false };
    internal IReadOnlyList<string> InputTypes { get; private set; } = Subgraphs.Types;

    internal void SetMode(GraphKind mode)
    {
        if (Canvas.Mode != mode)
        {
            stages.SelectedIndex = 0;
            Canvas.Palette?.Hide();
        }
        Canvas.Mode = mode;
        UpdateInputTypes();
        stages.IsVisible = mode == GraphKind.Shader;
        RefreshBlackboard();
        Refresh();
    }

    private void UpdateInputTypes()
    {
        InputTypes = Canvas.Mode == GraphKind.Shader && Canvas.ShaderStage != ShaderGraphStage.Subgraph
            ? ShaderGraphs.PropertyTypes : GraphModes.InputTypes(Canvas.Mode);
    }

    internal Func<VisualNode, bool>? CanRemoveInput
    {
        set => editor.CanRemoveInput = value;
    }

    private void RefreshBlackboard() => Blackboard.Refresh(GraphBlackboard.Inputs(editor.Graph).ToArray(), InputTypes);

    private void AddInput()
    {
        var names = GraphBlackboard.Inputs(editor.Graph).Select(item => item.Label).ToHashSet();
        var index = 1;
        string name;
        do
        {
            name = $"{UiLanguage.Get("NodeVariableNameDefault")} {index++}";
        } while (names.Contains(name));
        Canvas.AddNode("GraphInput", template: Subgraphs.Port(true, name, "Number", 0, 0));
    }

    private void AddReader(Guid id, Point? drop)
    {
        var input = GraphBlackboard.Inputs(editor.Graph).FirstOrDefault(node => node.Id == id);
        if (input is null)
        {
            return;
        }
        Point? position = null;
        if (drop is { } point)
        {
            if (Blackboard.TranslatePoint(point, Canvas) is not { } local || !new Rect(Canvas.Bounds.Size).Contains(local))
            {
                return;
            }
            position = Canvas.ToWorld(local);
        }
        Canvas.AddNode("BlackboardRead", position, template: GraphBlackboard.Read(input, 0, 0));
    }

    internal GraphCanvas Canvas { get; }
    internal GraphNavigator Navigator { get; } = new();
    internal event Action? ExtractRequested;
    internal event Action? NewLayerEffect;
    internal event Action? ShowInstances;
    internal Func<NodeGraph, bool>? AllowPaste
    {
        set => editor.AllowPaste = value;
    }
    public IReadOnlySet<Guid> SelectedIds => editor.Selected;

    public event Action? NumberDragStarted
    {
        add => Canvas.NumberDragStarted += value;
        remove => Canvas.NumberDragStarted -= value;
    }

    public event Action<NodeGraph?>? PreviewRequested
    {
        add => Canvas.PreviewRequested += value;
        remove => Canvas.PreviewRequested -= value;
    }

    public Func<VisualNode, string, double?>? NumberFallback
    {
        get => Canvas.NumberFallback;
        set => Canvas.NumberFallback = value;
    }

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

    private Button ActionButton(string icon, string tipId, Action action) => WorkbenchIcon.Button(icon, tipId, () =>
    {
        action();
        Canvas.Focus();
    });

    private void RefreshLanguage()
    {
        editor.RefreshDiagnostics();
        Refresh();
    }

    private void Refresh()
    {
        var inGroup = editor.CurrentGroup.HasValue;
        var tipId = !inGroup ? "GraphGroupCreate" : editor.IsCollapsed ? "GraphGroupExpand" : "GraphGroupCollapse";
        ToolTip.SetTip(group, UiLanguage.Get(tipId));
        group.IsEnabled = inGroup || editor.Selected.Count > 1;
        ungroup.IsEnabled = inGroup;
        duplicate.IsEnabled = editor.Selected.Count != 0;
        users.IsEnabled = editor.Graph.Nodes.Length > 0;
        extract.IsEnabled = duplicate.IsEnabled && !editor.Graph.Nodes.Any(node =>
            editor.Selected.Contains(node.Id) && !GraphModes.CanExtract(Canvas.Mode, node.Kind));
        remove.IsEnabled = duplicate.IsEnabled || editor.SelectedWire is not null;
        diagnostics.IsVisible = editor.Inspection.Errors.Count != 0;
        diagnostics.Text = editor.Inspection.Errors.FirstOrDefault();
        ToolTip.SetTip(diagnostics, diagnostics.IsVisible ? string.Join(Environment.NewLine, editor.Inspection.Errors) : null);
    }
}
