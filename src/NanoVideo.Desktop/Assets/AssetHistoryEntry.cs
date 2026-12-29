using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Assets;

internal sealed record AssetHistoryEntry(ProjectChange Change, string Action, ImportedFiles? Files);
