namespace NanoVideo.Core.Projects;

public sealed record MaterialPass(Guid ShaderId)
{
    public string PixelEntry { get; init; } = "PSMain";
    public string? VertexEntry { get; init; }
    public string? ComputeEntry { get; init; }
    public int MeshColumns { get; init; }
    public int MeshRows { get; init; }
    public int ElementCount { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool TransientStorage { get; init; }
    public double Scale { get; init; } = 1;
    public bool Enabled { get; init; } = true;
    public string? EnabledBy { get; init; }
    public Dictionary<string, int> Inputs { get; init; } = [];
}
