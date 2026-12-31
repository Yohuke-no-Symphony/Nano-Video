namespace NanoVideo.Core.Projects;

public sealed record RigBone(Guid Id, string Name, Vector2 Position, double Length)
{
    public Guid? ParentId { get; init; }
    public double Rotation { get; init; }
    public double MinRotation { get; init; } = -180;
    public double MaxRotation { get; init; } = 180;
}
