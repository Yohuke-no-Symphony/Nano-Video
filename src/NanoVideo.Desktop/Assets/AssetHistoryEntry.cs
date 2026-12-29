using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Assets;

internal sealed record AssetHistoryEntry(ProjectChange Change, string Action, ImportedFiles? Files)
{
    public Dictionary<Guid, ProjectHistory> AlternateHistories { get; } = [];
    public string[] RetainedVersions { get; init; } = [];
}
