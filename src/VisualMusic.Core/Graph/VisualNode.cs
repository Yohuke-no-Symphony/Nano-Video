namespace VisualMusic.Core.Graph;

public sealed record VisualNode(Guid Id, string Kind, string Label, double X, double Y)
{
    public Guid? AssetId { get; init; }
    public Guid? ScriptId { get; init; }
    public Guid? GraphId { get; init; }
    public double Gain { get; init; } = 1;
    public uint Color { get; init; } = 0xFF73D8C1;
    public string Source { get; init; } = "";
    public NodePort[] Ports { get; init; } = [];
    public Guid? GroupId { get; init; }
    public string? GroupName { get; init; }
    public bool Collapsed { get; init; }
    public Dictionary<string, string> Settings { get; init; } = [];
}
