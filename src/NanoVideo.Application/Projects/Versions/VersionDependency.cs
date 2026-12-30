namespace NanoVideo.Application.Projects;

/// <summary>Identifies the project input and the exact bytes retained for this version.</summary>
public sealed record VersionDependency(Guid Id, string Kind, string Path, string Hash, long Length);
