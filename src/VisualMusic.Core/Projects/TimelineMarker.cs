namespace VisualMusic.Core.Projects;

public sealed record TimelineMarker(Guid Id, string Name, double Start, MarkerKind Kind)
{
    public double Duration { get; init; }
    public uint Color { get; init; } = 0xFF73D8C1;
}
