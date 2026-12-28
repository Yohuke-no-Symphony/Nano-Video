namespace VisualMusic.Core.Graph;

public sealed record GraphAsset(Guid Id, string Name, NodeGraph Graph)
{
    public string Path { get; init; } = "";
    public GraphKind Kind { get; init; }
    public string Category { get; init; } = "";
}
