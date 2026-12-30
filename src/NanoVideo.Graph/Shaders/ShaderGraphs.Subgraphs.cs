using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static partial class ShaderGraphs
{
    public static IReadOnlyList<string> SubgraphTypes { get; } =
        ["Number", "Vector2", "Vector3", "Vector4", "Texture2D", "StructuredBuffer"];

    public static IReadOnlyList<string> ForStage(ShaderGraphStage stage) => Kinds.Where(kind => kind switch
    {
        "ShaderVertex" => stage == ShaderGraphStage.Vertex,
        "ShaderPixel" => stage == ShaderGraphStage.Pixel,
        "ShaderCompute" or "ShaderComputeBuffer" or "ShaderHistory" or "ShaderBufferHistory" =>
            stage == ShaderGraphStage.Compute,
        _ => true
    }).ToArray();

    // A file can supply rendering stages to the timeline while exposing only graph outputs and their dependencies to callers.
    internal static NodeGraph FunctionGraph(GraphAsset asset)
    {
        var graph = asset.Graph;
        if (asset.Kind == GraphKind.ShaderSubgraph || !graph.Nodes.Any(node => node.Kind == "GraphOutput"))
        {
            return graph;
        }
        return Upstream(graph, graph.Nodes.Where(node => node.Kind == "GraphOutput"));
    }

    private static NodeGraph Upstream(NodeGraph graph, IEnumerable<VisualNode> outputs)
    {
        var incoming = graph.Connections.ToLookup(edge => edge.To, edge => edge.From);
        var reads = graph.Nodes.Where(node => node.BlackboardInputId.HasValue)
            .ToLookup(node => node.Id, node => node.BlackboardInputId!.Value);
        var pending = new Stack<Guid>(outputs.Select(node => node.Id));
        HashSet<Guid> used = [];
        while (pending.TryPop(out var id))
        {
            if (!used.Add(id))
            {
                continue;
            }
            foreach (var dependency in incoming[id].Concat(reads[id]))
            {
                pending.Push(dependency);
            }
        }
        return new(graph.Nodes.Where(node => used.Contains(node.Id)).ToArray(),
            graph.Connections.Where(edge => used.Contains(edge.To)).ToArray());
    }

    public static GraphAsset CreateSubgraph(string name)
    {
        var input = Port(true, LanguageCatalog.Get("GraphLayerInput"), "Vector4", 40, 80);
        var output = Port(false, LanguageCatalog.Get("GraphLayerOutput"), "Vector4", 400, 80);
        return new(Guid.NewGuid(), name, new([input, output], [new(input.Id, "value", output.Id, "value")]))
        {
            Kind = GraphKind.ShaderSubgraph
        };
    }

    public static VisualNode Port(bool input, string label, string type, double x, double y)
    {
        if (!SubgraphTypes.Contains(type))
        {
            throw new ArgumentException(LanguageCatalog.Get("GraphInvalidInterface"), nameof(type));
        }
        if (type is "Number" or "Vector2")
        {
            return Subgraphs.Port(input, label, type, x, y);
        }
        return new(Guid.NewGuid(), input ? "GraphInput" : "GraphOutput", label, x, y)
        {
            Ports = [new("value", label, type, input)]
        };
    }

    public static void ValidateSubgraph(GraphAsset graph, Func<Guid, string>? source = null,
        IReadOnlyList<GraphAsset>? definitions = null)
    {
        var available = definitions ?? [];
        var function = FunctionGraph(graph);
        var children = GraphReferences.Resolve(function, available, graph);
        Subgraphs.ValidateReferences(function, available, graph);
        ValidateInterface(graph, source, available);
        foreach (var child in children.Where(child => child.Id != graph.Id))
        {
            ValidateInterface(child, source, available);
        }
    }

    private static void ValidateInterface(GraphAsset graph, Func<Guid, string>? source,
        IReadOnlyList<GraphAsset> definitions)
    {
        if (!GraphModes.IsShader(graph.Kind) || !Subgraphs.Ports(graph).Any(port => port.IsOutput))
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphSubgraphNeedsOutput", graph.Name));
        }
        var legal = ForStage(ShaderGraphStage.Subgraph);
        var refreshed = Subgraphs.Refresh(FunctionGraph(graph), definitions);
        var ordered = GraphCompiler.Order(refreshed);
        foreach (var node in ordered)
        {
            if (node.Kind is not ("GraphInput" or "GraphOutput" or "Subgraph" or "BlackboardRead") &&
                !legal.Contains(node.Kind))
            {
                throw Error(node, "ShaderGraphStage");
            }
            if (node.Kind == "GraphOutput" && !refreshed.Connections.Any(edge => edge.To == node.Id))
            {
                throw Error(node, "ShaderGraphInput", node.Label);
            }
            if (node.Kind == "ShaderFunction")
            {
                _ = ShaderGraphCompiler.FunctionSource(node, source);
            }
        }
    }
}
