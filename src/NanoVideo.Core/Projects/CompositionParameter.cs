namespace NanoVideo.Core.Projects;

/// <summary>A property exposed by the source composition. The display name can change while instances stay bound by Address.</summary>
public sealed record CompositionParameter(Guid Id, string Name, CompositionAddress Address);
