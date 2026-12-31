namespace NanoVideo.Core.Projects;

/// <summary>An inactive precomposition override. The source, instance path and property key identify the original target.</summary>
public sealed record SuspendedCompositionOverride(Guid CompositionId, CompositionOverride Edit, bool Legacy = false)
{
    public bool IsInput { get; init; }
    public Guid? ParentVariableId { get; init; }
    public PropertyBake[]? InputBakes { get; init; }
}
