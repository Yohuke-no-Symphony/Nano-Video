using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Graph;

/// <summary>Numeric ports reuse blackboard declaration IDs. Resolve external dependencies from the instance's Bindings.</summary>
public sealed record LayerEffectPort(Guid Id, string Label, LayerEffectPortKind Kind, PropertyReference Target);
