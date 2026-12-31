using Avalonia;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Core.Graph;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

public sealed partial class GraphEditorView : UserControl
{
    private readonly GraphEditorViewModel editor = new();

    public GraphEditorView()
    {
        InitializeComponent();
        DataContext = editor;
        Canvas = new(editor);
        Grid.SetColumn(Canvas, 1);
        Surface.Children.Add(Canvas);
        ShaderStageFilter.SelectionChanged += (_, _) =>
        {
            Canvas.ShaderStage = ShaderStageFilter.SelectedIndex switch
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
        Blackboard.AddRequested += AddInput;
        Blackboard.ReadRequested += AddReader;
        Blackboard.RemoveRequested += editor.RemoveInput;
        Blackboard.MoveRequested += editor.MoveInput;
        ScaleButton.Click += (_, _) => Canvas.ZoomAt(new Rect(Canvas.Bounds.Size).Center, 1);
        FitNodes.Command = CanvasAction(Canvas.Fit);
        LayerEffectCreate.Command = CanvasAction(() => NewLayerEffect?.Invoke());
        LayerEffectUsers.Command = CanvasAction(() => ShowInstances?.Invoke());
        ExtractGraph.Command = CanvasAction(() => ExtractRequested?.Invoke());
        AddNodeButton.Click += (_, _) => Canvas.ShowPalette(AddNodeButton);
        foreach (var button in new[] { Duplicate, RemoveNode, Group, Ungroup })
        {
            button.Click += (_, _) => Canvas.Focus();
        }

        editor.SelectionUpdated += Refresh;
        editor.GraphUpdated += Refresh;
        editor.GraphUpdated += RefreshBlackboard;
        Canvas.ZoomChanged += () => ScaleButton.Content = $"{Canvas.Zoom:P0}";
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += RefreshLanguage;
            RefreshLanguage();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= RefreshLanguage;
        Refresh();
    }

    internal GraphBlackboardView Blackboard => BlackboardView;
    internal IReadOnlyList<string> InputTypes { get; private set; } = Subgraphs.Types;

    internal void SetMode(GraphKind mode)
    {
        if (Canvas.Mode != mode)
        {
            ShaderStageFilter.SelectedIndex = 0;
            Canvas.Palette?.Hide();
        }
        Canvas.Mode = mode;
        UpdateInputTypes();
        ShaderStageFilter.IsVisible = mode == GraphKind.Shader;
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
    internal GraphNavigator Navigator => Navigation;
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

    private RelayCommand CanvasAction(Action action) => new(() =>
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
        ToolTip.SetTip(Group, UiLanguage.Get(tipId));
        Group.IsEnabled = inGroup || editor.Selected.Count > 1;
        Ungroup.IsEnabled = inGroup;
        Duplicate.IsEnabled = editor.Selected.Count != 0;
        LayerEffectUsers.IsEnabled = editor.Graph.Nodes.Length > 0;
        ExtractGraph.IsEnabled = Duplicate.IsEnabled && !editor.Graph.Nodes.Any(node =>
            editor.Selected.Contains(node.Id) && !GraphModes.CanExtract(Canvas.Mode, node.Kind));
        RemoveNode.IsEnabled = Duplicate.IsEnabled || editor.SelectedWire is not null;
        Diagnostics.IsVisible = editor.Inspection.Errors.Count != 0;
        Diagnostics.Text = editor.Inspection.Errors.FirstOrDefault();
        ToolTip.SetTip(Diagnostics, Diagnostics.IsVisible ? string.Join(Environment.NewLine, editor.Inspection.Errors) : null);
    }
}
