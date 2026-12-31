namespace NanoVideo.Core.Projects;

public sealed record TimelineMarker(Guid Id, string Name, VideoTime Start, MarkerKind Kind)
{
    public VideoTime Duration { get; init; }
    public uint Color { get; init; } = 0xFF73D8C1;
}
