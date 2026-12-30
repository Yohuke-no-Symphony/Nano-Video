using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

/// <summary>统一编辑器和自动化入口共享端口与节点范围。</summary>
public static class GraphModes
{
    private static readonly HashSet<string> shaderChildNodes = [.. ShaderGraphs.ForStage(ShaderGraphStage.Subgraph)];
    private static readonly string[] layerInputs = Subgraphs.Types.Where(t => t is not ("Series" or "Material")).ToArray();

    public static bool IsShader(GraphKind mode) => mode is GraphKind.Shader or GraphKind.ShaderSubgraph;

    public static GraphKind ChildKind(GraphKind mode) => IsShader(mode) ? GraphKind.ShaderSubgraph : GraphKind.Subgraph;

    public static IReadOnlyList<string> InputTypes(GraphKind mode) => mode switch
    {
        GraphKind.Subgraph => Subgraphs.Types,
        GraphKind.Shader => ShaderGraphs.PropertyTypes,
        GraphKind.ShaderSubgraph => ShaderGraphs.SubgraphTypes,
        GraphKind.Property or GraphKind.Script => LogicGraphs.Types,
        GraphKind.Vfx => ["Number", "Vector2", "Layer", "Notes"],
        _ => layerInputs
    };

    public static IReadOnlyList<string> OutputTypes(GraphKind mode) => mode switch
    {
        GraphKind.Subgraph => Subgraphs.Types,
        GraphKind.Shader => [],
        GraphKind.ShaderSubgraph => ShaderGraphs.SubgraphTypes,
        GraphKind.Property or GraphKind.Script => LogicGraphs.Types,
        _ => ["Layer"]
    };

    public static bool Supports(GraphKind mode, string kind) => mode switch
    {
        GraphKind.Vfx => VfxNodes.IsSupported(kind),
        GraphKind.Shader => ShaderGraphs.IsSupported(kind),
        GraphKind.ShaderSubgraph => kind is "GraphInput" or "GraphOutput" or "BlackboardRead" or "Subgraph" ||
            shaderChildNodes.Contains(kind),
        GraphKind.Property or GraphKind.Script => LogicGraphs.IsSupported(mode, kind),
        _ => !LogicGraphs.Events.Contains(kind) &&
            !kind.StartsWith("Vfx", StringComparison.Ordinal) &&
            (kind == "Shader" || !kind.StartsWith("Shader", StringComparison.Ordinal))
    };

    public static VisualNode Output(string name, string type, double x, double y) =>
        type is "Vector3" or "Vector4" or "Texture2D" or "StructuredBuffer" ? ShaderGraphs.Port(false, name, type, x, y) :
            Subgraphs.Port(false, name, type, x, y);

    public static VisualNode Input(string name, string type, double x, double y, double value = 0) =>
        type == "StructuredBuffer" ? ShaderGraphs.Port(true, name, type, x, y) :
        type is "Vector3" or "Vector4" or "Texture2D" ? ShaderGraphs.Property(name, type, x, y) :
            Subgraphs.Port(true, name, type, x, y, value);
}
