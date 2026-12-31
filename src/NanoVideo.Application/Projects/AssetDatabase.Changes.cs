using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static partial class AssetDatabase
{
    /// <summary>Checks a touched file against its saved revision, independent of unsaved editor changes.</summary>
    public static bool MatchesSavedContent(ProjectFile file, string path)
    {
        if (path == file.Path)
        {
            return file.ManifestRevision is not null && !TimelineFiles.ManifestChanged(file);
        }
        var relative = AssetDisk.Relative(file, path);
        var document = file.Document;
        var extension = Path.GetExtension(relative).ToLowerInvariant();
        if (extension is ".nvtimeline" or ".nvgraph")
        {
            var references = extension == ".nvtimeline" ? document.TimelineFiles : document.GraphFiles;
            return references.FirstOrDefault(r => r.Path == relative)?.Revision is { } revision &&
                TimelineFiles.Revision(AssetDisk.Resolve(file.DirectoryPath, relative)) == revision;
        }
        var expected = extension is ".cs" or ".hlsl"
            ? document.Scripts.FirstOrDefault(s => !s.Missing && s.Path == relative)?.SourceHash
            : ProjectResource.IsTextExtension(extension)
                ? document.Resources.FirstOrDefault(r => !r.Missing && r.Path == relative)?.Revision
                : null;
        return expected is not null && ReadHash(AssetDisk.Resolve(file.DirectoryPath, relative)) == expected;
    }

    public static bool HasExternalScriptChanges(ProjectFile file) =>
        ScriptFiles.HasExternalChanges(file) || file.Document.Resources.Any(r =>
            !r.Missing && r.Revision is not null && r.IsText && IsScriptInput(r) &&
            ReadHash(AssetDisk.Resolve(file.DirectoryPath, r.Path)) != r.Revision);

    public static bool IsScriptInput(ProjectResource item) => item.Extension == ".hlsli" || ScriptAssemblyPlan.IsInput(item);
}
