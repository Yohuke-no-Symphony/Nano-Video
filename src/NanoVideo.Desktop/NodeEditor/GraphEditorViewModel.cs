using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class GraphEditorViewModel
{
    private readonly HashSet<Guid> selected = [];
    private NodeGraph? clipboard;
    internal Func<NodeGraph, bool>? AllowPaste { get; set; }

    internal Func<VisualNode, bool>? CanRemoveInput { get; set; }

    public NodeGraph Graph { get; private set; } = new([], []);
    public GraphInspection Inspection { get; private set; } = GraphCompiler.Inspect(new([], []));
    public IReadOnlySet<Guid> Selected => selected;
    public Connection? SelectedWire { get; private set; }
    public event Action<NodeGraph>? Edited;
    public event Action<Guid?>? SelectionChanged;
    public event Action? SelectionUpdated;
    public event Action? GraphUpdated;

    public void RefreshDiagnostics()
    {
        if (Inspection.Errors.Count > 0)
        {
            Inspection = GraphCompiler.Inspect(Graph);
        }
    }

    public void SetGraph(NodeGraph graph)
    {
        if (ReferenceEquals(graph, Graph))
        {
            return;
        }

        Graph = graph;
        Inspection = GraphCompiler.Inspect(graph);
        var ids = graph.Nodes.Select(node => node.Id).ToHashSet();
        var changed = selected.RemoveWhere(id => !ids.Contains(id)) != 0;
        if (SelectedWire is not null && !graph.Connections.Contains(SelectedWire))
        {
            SelectedWire = null;
        }

        GraphUpdated?.Invoke();
        if (changed)
        {
            NotifySelection();
        }
    }

    public void Select(IEnumerable<Guid> ids, Connection? wire = null)
    {
        var requested = ids.ToHashSet();
        if (selected.SetEquals(requested) && wire == SelectedWire)
        {
            return;
        }

        SelectedWire = wire;
        selected.Clear();
        selected.UnionWith(requested);
        NotifySelection();
    }

    public void Add(VisualNode node)
    {
        Commit(Graph with { Nodes = [.. Graph.Nodes, node] });
        Select([node.Id]);
    }

    public void SetField(Guid id, NodeField field, string text)
    {
        var node = Graph.Nodes.FirstOrDefault(item => item.Id == id);
        if (node is null || field.Text == text)
        {
            return;
        }
        VisualNode updated;
        if (field.IsPort)
        {
            if (Graph.Connections.Any(wire => wire.To == id && wire.Input == field.Key))
            {
                return;
            }
            updated = NodeInputs.WithValue(node, field.Key, text);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new InvalidDataException(UiLanguage.Get("NodeNameRequired"));
            }
            updated = node with { Settings = new(node.Settings) { [field.Key] = text.Trim() } };
        }
        Transform([id], _ => updated);
    }

    public void Connect(Connection wire)
    {
        if (Graph.Connections.Contains(wire))
        {
            return;
        }
        var retained = Graph.Connections.Where(edge => edge.To != wire.To || edge.Input != wire.Input);
        Commit(Graph with { Connections = [.. retained, wire] });
    }

    public void Disconnect(Guid id, NodePort port)
    {
        var updated = Graph.Connections.Where(edge => port.IsOutput
            ? edge.From != id || edge.Output != port.Id
            : edge.To != id || edge.Input != port.Id).ToArray();
        if (updated.Length != Graph.Connections.Length)
        {
            Commit(Graph with { Connections = updated });
        }
    }

    public void Move(double dx, double dy)
    {
        if (selected.Count > 0 && (dx != 0 || dy != 0))
        {
            Transform(selected, node => node with { X = node.X + dx, Y = node.Y + dy });
        }
    }

    public void Delete()
    {
        if (SelectedWire is { } wire)
        {
            Commit(Graph with { Connections = Graph.Connections.Where(edge => edge != wire).ToArray() });
        }
        else if (selected.Count > 0)
        {
            var graph = Graph;
            foreach (var input in GraphBlackboard.Inputs(Graph).Where(node => selected.Contains(node.Id)))
            {
                if (CanRemoveInput?.Invoke(input) == false)
                {
                    return;
                }
                graph = GraphBlackboard.Remove(graph, input.Id);
            }
            Commit(new(graph.Nodes.Where(node => !selected.Contains(node.Id)).ToArray(),
                graph.Connections.Where(edge => !selected.Contains(edge.From) && !selected.Contains(edge.To)).ToArray()));
        }
    }

    public void RemoveInput(Guid id)
    {
        var input = GraphBlackboard.Inputs(Graph).FirstOrDefault(item => item.Id == id);
        if (input is not null && CanRemoveInput?.Invoke(input) != false)
        {
            Commit(GraphBlackboard.Remove(Graph, id));
        }
    }

    public void MoveInput(Guid id, int index)
    {
        var reordered = GraphBlackboard.Move(Graph, id, index);
        if (reordered != Graph)
        {
            Commit(reordered);
        }
    }

    public void Copy()
    {
        if (selected.Count != 0)
        {
            clipboard = new(Graph.Nodes.Where(node => selected.Contains(node.Id)).ToArray(),
                Graph.Connections.Where(edge => selected.Contains(edge.From) && selected.Contains(edge.To)).ToArray());
            SelectionUpdated?.Invoke();
        }
    }

    public void Paste(double x, double y)
    {
        if (clipboard is null || AllowPaste?.Invoke(clipboard) == false)
        {
            return;
        }

        var ids = clipboard.Nodes.ToDictionary(node => node.Id, _ => Guid.NewGuid());
        var groups = clipboard.Nodes.Where(node => node.GroupId.HasValue)
            .Select(node => node.GroupId!.Value).Distinct().ToDictionary(id => id, _ => Guid.NewGuid());
        var dx = x - clipboard.Nodes.Min(node => node.X);
        var dy = y - clipboard.Nodes.Min(node => node.Y);
        var added = clipboard.Nodes.Select(node => (node with
        {
            X = node.X + dx,
            Y = node.Y + dy,
            Id = ids[node.Id],
            GroupId = node.GroupId is { } group ? groups[group] : null,
            Settings = new(node.Settings),
            Ports = [.. node.Ports]
        }).RemapBlackboardInput(ids));
        var edges = clipboard.Connections.Select(edge => edge with { From = ids[edge.From], To = ids[edge.To] });
        Commit(new([.. Graph.Nodes, .. added], [.. Graph.Connections, .. edges]));
        Select(ids.Values);
    }

    public void Duplicate()
    {
        if (selected.Count == 0)
        {
            return;
        }
        Copy();
        var nodes = clipboard!.Nodes;
        Paste(nodes.Min(node => node.X) + 32, nodes.Min(node => node.Y) + 48);
    }

    public Guid? CurrentGroup
    {
        get
        {
            var groups = Graph.Nodes.Where(node => selected.Contains(node.Id)).Select(node => node.GroupId)
                .Distinct().ToArray();
            return groups.Length == 1 ? groups[0] : null;
        }
    }

    public bool IsCollapsed => CurrentGroup is { } group && Graph.Nodes.Any(node => node.GroupId == group && node.Collapsed);

    public void ToggleGroup()
    {
        if (CurrentGroup is { } group)
        {
            var collapsed = !IsCollapsed;
            var members = GroupMembers(group);
            Transform(members, node => node with { Collapsed = collapsed });
            Select(members);
        }
        else if (selected.Count > 1)
        {
            var id = Guid.NewGuid();
            var index = Graph.Nodes.Where(node => node.GroupId.HasValue).Select(node => node.GroupId).Distinct().Count() + 1;
            Transform(selected, node => node with { GroupId = id, GroupName = UiLanguage.Format("NodeGroupName", index), Collapsed = true });
        }
    }

    public void Ungroup()
    {
        if (CurrentGroup is { } group)
        {
            Transform(GroupMembers(group), node => node with { GroupId = null, GroupName = null, Collapsed = false });
        }
    }

    private HashSet<Guid> GroupMembers(Guid group)
    {
        return Graph.Nodes.Where(node => node.GroupId == group).Select(node => node.Id).ToHashSet();
    }

    private void Transform(HashSet<Guid> ids, Func<VisualNode, VisualNode> update)
    {
        Commit(Graph with { Nodes = Graph.Nodes.Select(node => ids.Contains(node.Id) ? update(node) : node).ToArray() });
    }

    private void Commit(NodeGraph graph)
    {
        graph = GraphBlackboard.Refresh(graph);
        SetGraph(graph);
        Edited?.Invoke(graph);
    }

    private void NotifySelection()
    {
        SelectionUpdated?.Invoke();
        SelectionChanged?.Invoke(selected.Count == 0 ? null : selected.Last());
    }
}
