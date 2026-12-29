using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>预合成结构编辑的候选工程。确认前不写文件，也不切换原活动合成。</summary>
public sealed record CompositionResourcePlan(ProjectDocument Document, Guid TimelineId, Guid TrackId, Guid ClipId,
    double Start, double Duration, string[] CreatedFiles, string[] SharedMedia, string[] SharedEffects, string[] SharedCompositions)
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
