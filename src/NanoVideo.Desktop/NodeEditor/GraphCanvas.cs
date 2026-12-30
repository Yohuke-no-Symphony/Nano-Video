using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphCanvas : Control
{
    private readonly GraphEditorViewModel editor;
    private Vector pan;
    private Vector initialPan;
    private Point anchor;
    private Point cursor;
    private GraphGesture gesture;
    private IPointer? activePointer;
    private ConnectionDrag? connection;
    private NodeSocket? hovered;
    private Guid[] originalSelection = [];
    private bool fitOnResize = true;
    private bool spacePressed;

    public GraphCanvas(GraphEditorViewModel editor)
    {
        this.editor = editor;
        Focusable = true;
        ClipToBounds = true;
        editor.SelectionUpdated += () =>
        {
            if (numberNode is not null && !editor.Selected.Contains(numberNode.Id))
            {
                EndGesture();
            }
            InvalidateVisual();
        };
        editor.GraphUpdated += Refresh;
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += RefreshLabels;
            RefreshLabels();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            EndGesture();
            UiLanguage.Changed -= RefreshLabels;
        };
        SizeChanged += (_, _) =>
        {
            if (fitOnResize)
            {
                Fit();
            }
        };
    }

    public double Zoom { get; private set; } = 1;
    public GraphScene Scene { get; private set; } = new(new([], []));
    public event Action<Guid>? EditSourceRequested;
    public event Action<Guid>? EnterSubgraph;
    public event Action? ZoomChanged;

    private void RefreshLabels()
    {
        if (Scene.LanguageId == UiLanguage.Current)
        {
            return;
        }
        Scene = new(editor.Graph, expandedPorts);
        if (hovered is not null)
        {
            hovered = Scene.Socket(hovered.NodeId, hovered.Port.Id, hovered.Port.IsOutput);
        }
        UpdatePortTip();
        InvalidateVisual();
    }

    private void UpdatePortTip()
    {
        ToolTip.SetTip(this, hovered is null ? null :
            UiLanguage.Format("GraphDisconnectPort", hovered.Label, hovered.Port.Type));
    }

    private void Refresh()
    {
        if (connection is not null || numberNode is not null)
        {
            EndGesture();
        }
        CancelField();
        var previous = Scene.Cards.SelectMany(card => card.Ids).ToHashSet();
        Scene = new(editor.Graph, expandedPorts);
        if (previous.Count == 0 || !editor.Graph.Nodes.Any(node => previous.Contains(node.Id)))
        {
            Fit();
        }
        hovered = null;
        InvalidateVisual();
    }

    public void Fit()
    {
        fitOnResize = true;
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var content = Scene.Bounds;
        var horizontal = Bounds.Width / (content.Width + 54);
        var vertical = Bounds.Height / (content.Height + 54);
        var fit = Math.Min(1.25, Math.Min(horizontal, vertical));
        Zoom = Scene.Cards.Length == 0 || !double.IsFinite(fit) || fit <= 0 ? 1 : fit;
        pan = new Rect(Bounds.Size).Center - content.Center * Zoom;
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }

    public void ZoomAt(Point focus, double zoom)
    {
        var origin = ToWorld(focus);
        fitOnResize = false;
        Zoom = Math.Clamp(zoom, Math.Min(0.1, Zoom), 4);
        pan = focus - origin * Zoom;
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }

    public Point ToScreen(Point point) => point * Zoom + pan;

    internal Point ToWorld(Point point) => (point - pan) / Zoom;

    internal ScriptAsset[] Scripts { get; set; } = [];
    internal GraphAsset[] Graphs { get; set; } = [];
    internal bool EditingChild { get; set; }
    internal GraphKind Mode { get; set; } = GraphKind.Subgraph;
    internal ShaderGraphStage? ShaderStage { get; set; }
    internal (double Zoom, Vector Pan) Viewport
    {
        get => (Zoom, pan);
        set
        {
            fitOnResize = false;
            (Zoom, pan) = value;
            ZoomChanged?.Invoke();
            InvalidateVisual();
        }
    }

    public void AddNode(string kind, Point? at = null, string? operation = null, ScriptAsset? script = null,
        GraphAsset? definition = null, VisualNode? template = null)
    {
        var center = ToWorld(new Rect(Bounds.Size).Center);
        var origin = at ?? center - new Vector(NodeCard.WIDTH / 2, 36);
        Rect next = new(origin, new Size(NodeCard.WIDTH, 86));
        while (at is null && Scene.Cards.Any(card => card.Bounds.Inflate(8).Intersects(next)))
        {
            next = next.Translate(new(36, 36));
        }
        if (!GraphModes.Supports(Mode, kind) || definition is not null && !Graphs.Contains(definition))
        {
            throw new InvalidOperationException(UiLanguage.Format("GraphNodeNotSupported", kind));
        }
        var node = kind switch
        {
            _ when template is not null => template with { X = next.Left, Y = next.Top },
            "Subgraph" when definition is not null => Subgraphs.Instance(definition, next.Left, next.Top),
            "GraphInput" when EditingChild => GraphModes.Input(UiLanguage.Get(NodeLabels.KindId(kind)),
                "Number", next.Left, next.Top),
            "GraphOutput" when EditingChild => GraphModes.Output(UiLanguage.Get(NodeLabels.KindId(kind)),
                GraphModes.OutputTypes(Mode)[0], next.Left, next.Top),
            _ when script is not null => script.AsNode() with { Id = Guid.NewGuid(), X = next.Left, Y = next.Top },
            _ => NodeCatalog.Create(kind, next.Left, next.Top)
        };
        if (operation is not null)
        {
            node.Settings["Operation"] = operation;
        }
        editor.Add(node);
        var bounds = Scene.Cards.Single(card => card.Ids.Contains(node.Id)).Bounds;
        if (at is null && (ToScreen(bounds.BottomRight).X >= Bounds.Width || ToScreen(bounds.BottomRight).Y >= Bounds.Height))
        {
            Fit();
        }
        Focus();
    }

    internal Flyout? Palette { get; private set; }

    internal void ShowPalette(Control anchorControl, Point? at = null)
    {
        Palette?.Hide();
        var flyout = new Flyout
        {
            Placement = at.HasValue ? PlacementMode.Pointer : PlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterClasses = { "workbench-menu" }
        };
        var palette = new NodePalette(NodePaletteEntry.ForProject(Scripts, Graphs, EditingChild, Mode, ShaderStage), entry =>
        {
            flyout.Hide();
            var current = entry.Script is null ? null : Scripts.FirstOrDefault(item => item.IsNode && item.Id == entry.Script.Id);
            var definition = Graphs.FirstOrDefault(item => item.Id == entry.Definition?.Id);
            if ((entry.Script is null || current is not null) && (entry.Definition is null || definition is not null))
            {
                AddNode(entry.Kind!, at, entry.Operation, current, definition);
            }
        });
        flyout.Content = palette;
        flyout.Opened += (_, _) => palette.BeginSearch();
        flyout.Closed += (_, _) =>
        {
            if (Palette == flyout)
            {
                Palette = null;
            }
        };
        Palette = flyout;
        flyout.ShowAt(anchorControl, at.HasValue);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        Focus();
        base.OnPointerWheelChanged(e);
        if (gesture == GraphGesture.None)
        {
            ZoomAt(e.GetPosition(this), Zoom * Math.Pow(1.15, e.Delta.Y));
        }
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Source != this)
        {
            return;
        }
        if (gesture == GraphGesture.AdjustNumber)
        {
            e.Handled = true;
            return;
        }
        Focus();
        var local = e.GetPosition(this);
        anchor = cursor = local;
        var point = ToWorld(local);
        var buttons = e.GetCurrentPoint(this).Properties;
        var socket = Scene.SocketAt(point, PortRadius);
        var additive = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        e.Handled = true;
        if (socket is not null && (buttons.IsRightButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Alt)))
        {
            editor.Disconnect(socket.NodeId, socket.Port);
            return;
        }

        if (buttons.IsMiddleButtonPressed || buttons.IsRightButtonPressed || spacePressed)
        {
            initialPan = pan;
            gesture = GraphGesture.Pan;
            fitOnResize = false;
        }
        else if (socket is not null)
        {
            connection = new(socket, editor.Inspection);
            gesture = GraphGesture.Connect;
        }
        else if (Scene.Cards.LastOrDefault(card => card.Bounds.Contains(point)) is { } card)
        {
            if (card.Sockets.FirstOrDefault(item => item.Port.Type == "Vector2" && item.Toggle.Contains(point)) is { } vector)
            {
                if (vector.Expanded)
                {
                    expandedPorts.Remove(vector.Key);
                }
                else
                {
                    expandedPorts.Add(vector.Key);
                }
                Refresh();
                return;
            }
            if (card.Fields.FirstOrDefault(item => item.Bounds.Contains(point)) is { } field)
            {
                editor.Select(card.Ids);
                if (field.CompactPort is { } compact)
                {
                    // Expose component ports alongside the expanded input.
                    expandedPorts.Add((card.Members[0].Id, compact, false));
                    Refresh();
                    card = Scene.Cards.First(item => item.Members[0].Id == card.Members[0].Id);
                    field = card.Fields.First(item => item.Key == field.Key);
                }
                EditField(card, field);
                return;
            }
            if (card.Fields.FirstOrDefault(item => item.IsPort && item.LabelBounds.Contains(point)) is { } numeric)
            {
                editor.Select(card.Ids);
                StartAdjusting(card.Members[0], numeric, e.Pointer);
                return;
            }
            var selected = card.Ids.All(editor.Selected.Contains);
            if (e.ClickCount == 2)
            {
                editor.Select(card.Ids);
                if (card.Grouped)
                {
                    editor.ToggleGroup();
                }
                else if (card.Members[0].Kind == "Subgraph")
                {
                    EnterSubgraph?.Invoke(card.Members[0].Id);
                }
                else if (card.Members[0].Kind is "Code" or "Draw" or "Shader")
                {
                    EditSourceRequested?.Invoke(card.Members[0].Id);
                }
                return;
            }

            if (additive)
            {
                editor.Select(selected ? editor.Selected.Except(card.Ids) : editor.Selected.Union(card.Ids));
                if (selected)
                {
                    return;
                }
            }
            else if (!selected)
            {
                editor.Select(card.Ids);
            }
            gesture = GraphGesture.Move;
        }
        else if (WireAt(point) is { } wire)
        {
            editor.Select([], wire);
            return;
        }
        else
        {
            originalSelection = additive ? editor.Selected.ToArray() : [];
            editor.Select(originalSelection);
            gesture = GraphGesture.Marquee;
        }
        activePointer = e.Pointer;
        activePointer.Capture(this);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        cursor = e.GetPosition(this);
        if (gesture == GraphGesture.AdjustNumber)
        {
            if (e.Pointer == activePointer)
            {
                AdjustNumber();
            }
            e.Handled = true;
            return;
        }
        if (gesture == GraphGesture.Pan)
        {
            pan = initialPan + (cursor - anchor);
        }

        var point = ToWorld(cursor);
        var port = Scene.SocketAt(point, PortRadius);
        var card = Scene.Cards.LastOrDefault(item => item.Bounds.Contains(point));
        Cursor = port is null && card?.Fields.Any(field => field.IsPort && field.LabelBounds.Contains(point)) == true
            ? numberCursor : null;
        if (hovered != port)
        {
            hovered = port;
            UpdatePortTip();
            InvalidateVisual();
        }
        if (gesture != GraphGesture.None)
        {
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (gesture == GraphGesture.None)
        {
            return;
        }

        cursor = e.GetPosition(this);
        if (gesture == GraphGesture.AdjustNumber)
        {
            if (activePointer == e.Pointer)
            {
                AdjustNumber();
                EndGesture(true);
            }
            e.Handled = true;
            return;
        }
        var completed = gesture;
        var drag = connection;
        EndGesture();
        switch (completed)
        {
            case GraphGesture.Pan when e.InitialPressMouseButton == MouseButton.Right && ((Vector)(cursor - anchor)).Length < 3:
                pan = initialPan;
                ShowPalette(this, ToWorld(anchor));
                break;
            case GraphGesture.Move when ((Vector)(cursor - anchor)).Length >= 2:
                fitOnResize = false;
                var delta = (cursor - anchor) / Zoom;
                editor.Move(delta.X, delta.Y);
                break;
            case GraphGesture.Connect when drag is not null:
                var to = Scene.SocketAt(ToWorld(cursor), PortRadius);
                if (drag.ConnectTo(to) is { } connectionToAdd)
                {
                    editor.Connect(connectionToAdd);
                }
                break;
            case GraphGesture.Marquee:
                var selected = Scene.Cards.Where(card => Marquee.Intersects(card.Bounds)).SelectMany(card => card.Ids);
                editor.Select(originalSelection.Union(selected));
                break;
        }
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (activePointer is not null)
        {
            EndGesture();
        }
    }

    private void EndGesture(bool commit = false)
    {
        gesture = GraphGesture.None;
        connection = null;
        var pointer = activePointer;
        activePointer = null;
        if (pointer?.Captured == this)
        {
            pointer.Capture(null);
        }
        FinishAdjusting(commit);
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        spacePressed = false;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space)
        {
            spacePressed = false;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Source != this)
        {
            return;
        }
        if (gesture == GraphGesture.AdjustNumber)
        {
            if (e.Key == Key.Escape)
            {
                EndGesture();
            }
            e.Handled = true;
            return;
        }
        var command = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        switch (e.Key)
        {
            case Key.Delete or Key.Back:
                editor.Delete();
                break;
            case Key.A when command:
                editor.Select(editor.Graph.Nodes.Select(node => node.Id));
                break;
            case Key.C when command:
                editor.Copy();
                break;
            case Key.V when command:
                var point = ToWorld(new Rect(Bounds.Size).Center);
                editor.Paste(point.X - NodeCard.WIDTH / 2, point.Y - 32);
                break;
            case Key.D when command:
                editor.Duplicate();
                break;
            case Key.G when command && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                editor.Ungroup();
                break;
            case Key.G when command:
                editor.ToggleGroup();
                break;
            case Key.F when !command:
                Fit();
                break;
            case Key.Space:
                spacePressed = true;
                break;
            case Key.Escape:
                EndGesture();
                editor.Select([]);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private double PortRadius => Math.Clamp(9 / Zoom, 7, 11);
    private Rect Marquee => new Rect(ToWorld(anchor), ToWorld(cursor)).Normalize();
    private Vector Offset(Guid id) => gesture == GraphGesture.Move && editor.Selected.Contains(id)
        ? (cursor - anchor) / Zoom : default;
}
