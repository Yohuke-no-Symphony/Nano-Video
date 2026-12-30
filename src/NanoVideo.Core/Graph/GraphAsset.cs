namespace NanoVideo.Core.Graph;

public sealed record GraphAsset(Guid Id, string Name, NodeGraph Graph)
{
    public string Path { get; init; } = "";
    public GraphKind Kind { get; init; }
    public string Category { get; init; } = "";

    // 图的创建模板不决定能否被引用。只有挂载到时间轴时才需要相应的根输出。
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasTimelineOutput => Kind switch
    {
        GraphKind.Shader => Graph.Nodes.Count(node => node.Kind == "ShaderPixel") == 1 &&
            Graph.Nodes.Count(node => node.Kind == "ShaderVertex") <= 1,
        GraphKind.Property or GraphKind.Script => Graph.Nodes.Any(node => node.Kind == "GraphOutput"),
        GraphKind.Generator or GraphKind.Filter or GraphKind.Transition or GraphKind.Vfx =>
            Graph.Nodes.Count(node => node.Kind == "GraphOutput" && node.Ports is [{ Type: "Layer", IsOutput: false }]) == 1 &&
            Graph.Nodes.All(node => node.Kind != "GraphInput" ||
                node.Ports is [{ Type: var type }] && SupportsTimelineInput(type)),
        _ => false
    };

    // 材质、序列和中间粒子阶段需要父图接线，时间轴本身不能提供。
    public bool SupportsTimelineInput(string type) => Kind == GraphKind.Vfx
        ? type is "Number" or "Vector2" or "Layer" or "Notes"
        : type is "Number" or "Vector2" or "Vector3" or "Vector4" or "Layer" or "Audio" or "Notes";

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LayerEffectDefinition? Definition { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PackageOriginId { get; init; }
}
