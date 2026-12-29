namespace NanoVideo.Application.Projects;

public sealed record ProjectVersion(string Id, Guid TimelineId, string TimelineName, VersionDependency[] Dependencies);
