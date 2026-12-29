using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class Subgraphs
{
    public static IReadOnlyList<string> Types { get; } = ["Number", "Layer", "Series", "Audio", "Notes", "Vector2", "Material"];

    public static GraphAsset Create(string name)
    {
        var input = Port(true, LanguageCatalog.Get("GraphLayerInput"), "Layer", 40, 80);
        var output = Port(false, LanguageCatalog.Get("GraphLayerOutput"), "Layer", 400, 80);
        return new(Guid.NewGuid(), name, new([input, output], [new(input.Id, "value", output.Id, "value")]));
    }

    public static VisualNode Port(bool input, string name, string type, double x, double y, double defaultValue = 0)
    {
        if (!Types.Contains(type) || !double.IsFinite(defaultValue))
        {
            throw new ArgumentException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        return new(Guid.NewGuid(), input ? "GraphInput" : "GraphOutput", name, x, y)
        {
            Ports =
            [
                new("value", name, type, input)
                {
                    DefaultValue = input && type == "Number" ? defaultValue : null,
                    VectorDefaultValue = input && type == "Vector2" ? new(0, 0) : null
                }
            ]
        };
    }

    public static VisualNode Port(bool input, string name, string type, double x, double y, Vector2 defaultValue)
    {
        if (type != "Vector2" || !defaultValue.IsFinite)
        {
            throw new ArgumentException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        var node = Port(input, name, type, x, y);
        return node with { Ports = [node.Ports[0] with { VectorDefaultValue = input ? defaultValue : null }] };
    }

    public static VisualNode Instance(GraphAsset asset, double x, double y) =>
        new(Guid.NewGuid(), "Subgraph", asset.Name, x, y) { GraphId = asset.Id, Ports = Ports(asset) };

    public static NodePort[] Ports(GraphAsset asset)
    {
        List<NodePort> ports = [];
        foreach (var node in asset.Graph.Nodes.Where(n => n.Kind is "GraphInput" or "GraphOutput"))
        {
            if (node.Ports is not [{ Id: "value" } port] || port.IsOutput != (node.Kind == "GraphInput") ||
                !Types.Contains(port.Type) || port.VectorDefaultValue is { IsFinite: false })
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphInvalidSubgraphPort", asset.Name, node.Label));
            }
            ports.Add(port with { Id = node.Id.ToString("N"), Name = node.Label, IsOutput = !port.IsOutput });
        }
        return ports.ToArray();
    }

    // 保留失效的连线，让父图可定位并修复，不以同名端口猜测重连。
    public static NodeGraph Refresh(NodeGraph graph, IReadOnlyList<GraphAsset> definitions)
    {
        graph = VectorPorts.Upgrade(graph);
        VisualNode[]? nodes = null;
        for (var i = 0; i < graph.Nodes.Length; i++)
        {
            var node = graph.Nodes[i];
            NodePort[]? ports = node.Kind switch
            {
                "Subgraph" => definitions.FirstOrDefault(item => item.Id == node.GraphId) is { } child ? DisplayPorts(child) : [],
                "Time" when !node.Ports.Any(port => port.Id == "timelineSeconds") => NodeCatalog.Create("Time", 0, 0).Ports,
                _ => null
            };
            if (ports is not null && !node.Ports.SequenceEqual(ports))
            {
                nodes ??= [.. graph.Nodes];
                nodes[i] = node with { Ports = ports };
            }
        }
        return GraphBlackboard.Refresh(nodes is null ? graph : graph with { Nodes = nodes });
    }

    private static NodePort[] DisplayPorts(GraphAsset asset)
    {
        try
        {
            return Ports(asset);
        }
        catch (InvalidDataException)
        {
            // 手工编辑的定义无效时仍然允许打开父图并断开或替换引用。
            return [];
        }
    }

    public static void ValidateReferences(NodeGraph graph, IReadOnlyList<GraphAsset> definitions, GraphAsset? owner = null)
    {
        foreach (var asset in GraphReferences.Resolve(graph, definitions, owner))
        {
            _ = Ports(asset);
        }
    }

    public static NodeGraph Expand(NodeGraph root, IReadOnlyList<GraphAsset> definitions)
    {
        if (!root.Nodes.Any(node => node.Kind is "Subgraph" or "GraphInput" or "GraphOutput" or "BlackboardRead"))
        {
            return Refresh(root, definitions);
        }
        ValidateReferences(root, definitions);
        return new SubgraphExpansion(definitions).Expand(root);
    }
}
