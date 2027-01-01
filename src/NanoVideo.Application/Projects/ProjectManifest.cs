using System.Collections.Immutable;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal sealed record ProjectManifest(
    int FormatVersion,
    string Name,
    string ScriptNamespace,
    Guid TimelineId,
    FileReference[] TimelineFiles,
    FileReference[] GraphFiles,
    ProjectAsset[] Assets,
    ScriptAsset[] Scripts,
    AssetFolder[] Folders,
    ImmutableDictionary<Guid, Guid> AssetFolderIds,
    ImmutableDictionary<Guid, Guid> ScriptFolderIds,
    ProjectResource[]? Resources = null,
    NamedSubclip[]? Subclips = null,
    ProjectDefaults? Defaults = null,
    SettingsValues? Settings = null)
{
    public static ProjectManifest Capture(ProjectDocument project) => new(
        project.FormatVersion, project.Name, project.ScriptNamespace, project.TimelineId, project.TimelineFiles,
        project.GraphFiles, project.Assets.Select(a => a with { OffsetSeconds = 0 }).ToArray(),
        project.Scripts.Select(s => s.Path is null ? s : s with { Source = "" }).ToArray(),
        project.Folders, project.AssetFolderIds, project.ScriptFolderIds,
        project.Resources.Select(r => r with { Source = "" }).ToArray(), project.Subclips,
        project.Defaults == new ProjectDefaults() ? null : project.Defaults,
        project.Settings.Pages.Count == 0 ? null : project.Settings);

    public ProjectDocument ToProject()
    {
        if (TimelineFiles is not { Length: > 0 } || GraphFiles is null || Assets is null || Scripts is null ||
            Folders is null || AssetFolderIds is null || ScriptFolderIds is null ||
            TimelineFiles.All(item => item.Id != TimelineId))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectManifestIncomplete"));
        }
        Defaults?.Validate();
        return ProjectDocument.CreateDefault(Name) with
        {
            FormatVersion = FormatVersion, ScriptNamespace = ScriptNamespace,
            Defaults = Defaults ?? new(), Settings = Settings ?? new(),
            TimelineId = TimelineId, TimelineFiles = TimelineFiles, GraphFiles = GraphFiles, Assets = Assets,
            Scripts = Scripts, Resources = Resources ?? [], Subclips = Subclips ?? [],
            Folders = Folders, AssetFolderIds = AssetFolderIds, ScriptFolderIds = ScriptFolderIds
        };
    }
}
