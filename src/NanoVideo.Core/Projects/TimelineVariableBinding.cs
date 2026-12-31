namespace NanoVideo.Core.Projects;

public sealed record TimelineVariableBinding(Guid VariableId, CompositionAddress Address)
{
    public bool Rgba { get; init; }
}
