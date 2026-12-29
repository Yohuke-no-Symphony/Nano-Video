namespace NanoVideo.Core.Graph;

public sealed record GraphAsset(Guid Id, string Name, NodeGraph Graph)
{
    public string Path { get; init; } = "";
    public GraphKind Kind { get; init; }
    public string Category { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LayerEffectDefinition? Definition { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PackageOriginId { get; init; }
}
