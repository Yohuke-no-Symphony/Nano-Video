namespace NanoVideo.Core.Projects;

public sealed record RigAnimationLayer(Guid Id, string Name, Guid InitialState, RigState[] States, RigTransition[] Transitions)
{
    public bool Muted { get; init; }
    public bool Additive { get; init; }
    public double Weight { get; init; } = 1;
}
