namespace NanoVideo.Core.Projects;

public sealed record MaterialPass(Guid ShaderId)
{
    public string PixelEntry { get; init; } = "PSMain";
    public string? VertexEntry { get; init; }
    public string? ComputeEntry { get; init; }
    public double Scale { get; init; } = 1;
    public bool Enabled { get; init; } = true;
    public string? EnabledBy { get; init; }
    public Dictionary<string, int> Inputs { get; init; } = [];
}
