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
        var children = GraphReferences.Resolve(graph.Graph, available, graph);
        ValidateInterface(graph, source, available);
        foreach (var child in children.Where(child => child.Id != graph.Id))
        {
            ValidateInterface(child, source, available);
        }
    }

    private static void ValidateInterface(GraphAsset graph, Func<Guid, string>? source,
        IReadOnlyList<GraphAsset> definitions)
    {
        if (graph.Kind != GraphKind.ShaderSubgraph || !Subgraphs.Ports(graph).Any(port => port.IsOutput))
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphSubgraphNeedsOutput", graph.Name));
        }
        var legal = ForStage(ShaderGraphStage.Subgraph);
        var refreshed = Subgraphs.Refresh(graph.Graph, definitions);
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
