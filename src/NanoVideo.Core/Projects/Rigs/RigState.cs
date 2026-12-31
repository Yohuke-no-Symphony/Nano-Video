namespace NanoVideo.Core.Projects;

public sealed record RigState(Guid Id, string Name, Guid AnimationId)
{
    public bool Loop { get; init; }
    public bool SyncToSource { get; init; }
    public double Offset { get; init; }
    public double Speed { get; init; } = 1;
}
