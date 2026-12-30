using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class Subgraphs
{
    public static IReadOnlyList<string> Types { get; } = ["Number", "Layer", "Series", "Audio", "Notes", "Vector2", "Vector3", "Vector4", "Material"];

    public static GraphAsset Create(string name)
    {
        var input = Port(true, LanguageCatalog.Get("GraphLayerInput"), "Layer", 40, 80);
        var output = Port(false, LanguageCatalog.Get("GraphLayerOutput"), "Layer", 400, 80);
        return new(Guid.NewGuid(), name, new([input, output], [new(input.Id, "value", output.Id, "value")]));
    }

    public static VisualNode Port(bool input, string name, string type, double x, double y, double defaultValue = 0)
    {
        if ((!Types.Contains(type) && !GraphModes.InputTypes(GraphKind.Vfx).Contains(type)) || !double.IsFinite(defaultValue))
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
        var graph = GraphModes.IsShader(asset.Kind) ? ShaderGraphs.FunctionGraph(asset) : asset.Graph;
        foreach (var node in graph.Nodes.Where(n => n.Kind is "GraphInput" or "GraphOutput"))
        {
            var types = node.Kind == "GraphInput" ? GraphModes.InputTypes(asset.Kind) : GraphModes.OutputTypes(asset.Kind);
            if (node.Ports is not [{ Id: "value" } port] || port.IsOutput != (node.Kind == "GraphInput") ||
                !types.Contains(port.Type) ||
                port.VectorDefaultValue is { IsFinite: false })
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphInvalidSubgraphPort", asset.Name, node.Label));
            }
            if (port.IsOutput && port.Type is "Vector3" or "Vector4")
            {
                if (!GraphInputDefaults.TryGet(node, out var initial))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("GraphInvalidSubgraphPort", asset.Name, node.Label));
                }
                port = port with { ExtendedDefaultValue = initial, Widget = node.Settings.GetValueOrDefault("Widget") };
            }
            ports.Add(port with { Id = node.Id.ToString("N"), Name = node.Label, IsOutput = !port.IsOutput });
        }
        return ports.ToArray();
    }

    // Keep broken wires visible for repair in the parent graph. Never guess reconnections from port names.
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
            // Allow users to open the parent graph and disconnect or replace invalid hand-edited definitions.
            return [];
        }
    }

    public static bool IsReferenceOnly(GraphAsset graph) => !graph.HasTimelineOutput &&
        graph.Graph.Nodes.Any(node => node.Kind == "GraphOutput") &&
        (graph.Kind != GraphKind.Shader || !graph.Graph.Nodes.Any(node =>
            node.Kind is "ShaderVertex" or "ShaderPixel" or "ShaderCompute" or "ShaderComputeBuffer"));

    public static bool CanReference(GraphAsset owner, GraphAsset child, IReadOnlyList<GraphAsset> definitions)
    {
        if (owner.Id == child.Id || GraphModes.IsShader(owner.Kind) != GraphModes.IsShader(child.Kind))
        {
            return false;
        }
        return ReferenceError(owner, child, definitions) is null;
    }

    public static string? ReferenceError(GraphAsset owner, GraphAsset child, IReadOnlyList<GraphAsset> definitions)
    {
        try
        {
            ValidateReferences(new([Instance(child, 0, 0)], []), definitions, owner);
            return null;
        }
        catch (InvalidDataException error)
        {
            return error.Message;
        }
    }

    public static void ValidateReferences(NodeGraph graph, IReadOnlyList<GraphAsset> definitions, GraphAsset? owner = null)
    {
        var mode = owner?.Kind ?? GraphKind.Generator;
        foreach (var asset in GraphReferences.Resolve(graph, definitions, owner))
        {
            if (asset.Id == owner?.Id)
            {
                continue;
            }
            if (asset.Definition is not null)
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphReferenceHost", asset.Name));
            }
            if (GraphModes.IsShader(asset.Kind) != GraphModes.IsShader(mode))
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphNodeNotSupported", asset.Name));
            }
            var ports = Ports(asset);
            if (!ports.Any(port => port.IsOutput))
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphSubgraphNeedsOutput", asset.Name));
            }
            foreach (var port in ports)
            {
                var supported = port.IsOutput ? GraphModes.OutputTypes(mode) : GraphModes.InputTypes(mode);
                if (!supported.Contains(port.Type))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("GraphReferenceUnsupported", asset.Name, port.Name + " · " + port.Type));
                }
            }

            var body = GraphModes.IsShader(mode) ? ShaderGraphs.FunctionGraph(asset) : asset.Graph;
            foreach (var node in body.Nodes)
            {
                if (node.Kind is not ("GraphInput" or "GraphOutput") && !GraphModes.CanExtract(mode, node.Kind))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("GraphReferenceUnsupported", asset.Name, NodeLabels.Title(node)));
                }
            }
        }
    }

    public static NodeGraph Expand(NodeGraph root, IReadOnlyList<GraphAsset> definitions, GraphAsset? owner = null)
    {
        if (!root.Nodes.Any(node => node.Kind is "Subgraph" or "GraphInput" or "GraphOutput" or "BlackboardRead"))
        {
            return Refresh(root, definitions);
        }
        ValidateReferences(root, definitions, owner);
        return new SubgraphExpansion(definitions).Expand(root);
    }
}
