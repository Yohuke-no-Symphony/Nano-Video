using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>图输入同时是黑板声明。读取节点按标识取值，图接口沿用声明在节点数组中的顺序。</summary>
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
        // 只替换声明所占的槽位，系统端口和普通节点维持原有顺序。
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

    // 特效根图在展开子图前已将 GraphInput 编译成 EffectInput，声明标识保持不变。
    internal static bool IsSource(VisualNode node) => GraphInputDefaults.IsDeclaration(node) && HasOutput(node);
}
