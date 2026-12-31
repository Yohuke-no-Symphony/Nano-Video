using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Candidate project for a structural edit to a precomposition. Leaves files and the active composition unchanged until confirmation.</summary>
public sealed record CompositionResourcePlan(ProjectDocument Document, Guid TimelineId, Guid TrackId, Guid ClipId,
    VideoTime Start, VideoTime Duration, string[] CreatedFiles, string[] SharedMedia, string[] SharedEffects, string[] SharedCompositions)
{
    public void CheckNewFiles(string projectPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        foreach (var relative in CreatedFiles)
        {
            var path = AssetDisk.Resolve(directory, relative);
            if (Path.Exists(path) || Path.Exists(path + ".meta"))
            {
                throw new IOException(LanguageCatalog.Format("ProjectFileAlreadyExists", relative));
            }
        }
    }
}
