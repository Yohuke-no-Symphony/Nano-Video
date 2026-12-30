using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

/// <summary>Shares the same port and node scope between editor and automation entry points.</summary>
public static class GraphModes
{
    private static readonly HashSet<string> shaderChildNodes = [.. ShaderGraphs.ForStage(ShaderGraphStage.Subgraph)];
    private static readonly string[] layerOutputs = ["Layer", .. Subgraphs.Types.Where(t => t != "Layer")];
    private static readonly string[] particleInputs =
        ["Number", "Vector2", "Layer", "Notes", "Material", "VfxSource", "VfxSpawn", "VfxParticles", "VfxForce", "VfxColor"];
    private static readonly string[] particleOutputs = ["Layer", .. particleInputs.Where(type => type != "Layer")];

    public static bool IsShader(GraphKind mode) => mode is GraphKind.Shader or GraphKind.ShaderSubgraph;

    public static bool CanExtract(GraphKind mode, string kind) =>
        kind is not ("GraphInput" or "GraphOutput" or "Output") &&
        (IsShader(mode) ? kind is "BlackboardRead" or "Subgraph" || shaderChildNodes.Contains(kind) : Supports(mode, kind));

    public static IReadOnlyList<string> InputTypes(GraphKind mode) => mode switch
    {
        GraphKind.Shader or GraphKind.ShaderSubgraph => ShaderGraphs.SubgraphTypes,
        GraphKind.Property or GraphKind.Script => LogicGraphs.Types,
        GraphKind.Vfx => particleInputs,
        _ => Subgraphs.Types
    };

    public static IReadOnlyList<string> OutputTypes(GraphKind mode) => mode switch
    {
        GraphKind.Subgraph => Subgraphs.Types,
        GraphKind.Shader or GraphKind.ShaderSubgraph => ShaderGraphs.SubgraphTypes,
        GraphKind.Vfx => particleOutputs,
        GraphKind.Property or GraphKind.Script => LogicGraphs.Types,
        _ => layerOutputs
    };

    public static bool Supports(GraphKind mode, string kind) => mode switch
    {
        GraphKind.Vfx => VfxNodes.IsSupported(kind),
        GraphKind.Shader => kind == "GraphOutput" || ShaderGraphs.IsSupported(kind),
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
