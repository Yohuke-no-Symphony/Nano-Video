namespace NanoVideo.Core.Projects;

public sealed record RigIk(Guid Id, string Name, Guid BoneId, Vector2 Target)
{
    public int Bend { get; init; } = 1;
    public double Weight { get; init; } = 1;
}
