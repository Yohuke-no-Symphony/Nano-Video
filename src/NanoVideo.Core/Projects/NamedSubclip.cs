namespace NanoVideo.Core.Projects;

/// <summary>A reusable source range in the project. Placement copies the interval so later edits leave existing clips unchanged.</summary>
public sealed record NamedSubclip(Guid Id, string Name, SourceSelection Selection);
