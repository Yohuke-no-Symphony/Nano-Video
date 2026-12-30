using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>Graph inputs double as blackboard declarations. Read nodes look up values by ID. The graph interface follows declaration order in the node array.</summary>
public static class GraphBlackboard
{
    public static IEnumerable<VisualNode> Inputs(NodeGraph graph) => graph.Nodes.Where(IsInput);

    public static NodeGraph Move(NodeGraph graph, Guid id, int targetIndex)
    {
        var inputs = Inputs(graph).ToList();
        var current = inputs.FindIndex(node => node.Id == id);
        if (current < 0 || current == targetIndex || targetIndex < 0 || targetIndex >= inputs.Count)
        {
            return graph;
        }

        var moved = inputs[current];
        inputs.RemoveAt(current);
        inputs.Insert(targetIndex, moved);
        // Replace only slots occupied by declarations. Preserve the order of system ports and regular nodes.
        var index = 0;
        return graph with { Nodes = graph.Nodes.Select(node => IsInput(node) ? inputs[index++] : node).ToArray() };
    }

    public static VisualNode Read(VisualNode input, double x, double y)
    {
        if (!IsInput(input) || !HasOutput(input))
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        return new(Guid.NewGuid(), "BlackboardRead", input.Label, x, y)
        {
            Settings = new() { ["InputId"] = input.Id.ToString("N") },
            Ports = [.. input.Ports]
        };
    }

    public static NodeGraph Refresh(NodeGraph graph)
    {
        if (!graph.Nodes.Any(node => node.Kind == "BlackboardRead"))
        {
            return graph;
        }

        Dictionary<Guid, VisualNode> inputs = [];
        foreach (var input in graph.Nodes.Where(IsSource))
        {
            inputs.TryAdd(input.Id, input);
        }

        VisualNode[]? nodes = null;
        for (var i = 0; i < graph.Nodes.Length; i++)
        {
            var node = graph.Nodes[i];
            if (node.BlackboardInputId is not { } id || !inputs.TryGetValue(id, out var input) ||
                node.Label == input.Label && node.Ports.SequenceEqual(input.Ports))
            {
                continue;
            }
            nodes ??= [.. graph.Nodes];
            nodes[i] = node with { Label = input.Label, Ports = [.. input.Ports] };
        }
        return nodes is null ? graph : graph with { Nodes = nodes };
    }

    public static NodeGraph Remove(NodeGraph graph, Guid id)
    {
        if (!Inputs(graph).Any(node => node.Id == id))
        {
            return graph;
        }

        var removed = graph.Nodes.Where(node => node.BlackboardInputId == id).Select(node => node.Id).ToHashSet();
        removed.Add(id);
        return new(graph.Nodes.Where(node => !removed.Contains(node.Id)).ToArray(),
            graph.Connections.Where(edge => !removed.Contains(edge.From) && !removed.Contains(edge.To)).ToArray());
    }

    private static bool IsInput(VisualNode node) => node.Kind == "GraphInput" && GraphInputDefaults.IsDeclaration(node);

    private static bool HasOutput(VisualNode node) => node.Id != Guid.Empty &&
        node.Ports is [{ Id: "value", IsOutput: true } port] &&
        (Subgraphs.Types.Contains(port.Type) || ShaderGraphs.SubgraphTypes.Contains(port.Type) ||
            GraphModes.InputTypes(GraphKind.Vfx).Contains(port.Type));

    // Effect roots compile GraphInput to EffectInput before expanding subgraphs and preserve declaration IDs.
    internal static bool IsSource(VisualNode node) => GraphInputDefaults.IsDeclaration(node) && HasOutput(node);
}
