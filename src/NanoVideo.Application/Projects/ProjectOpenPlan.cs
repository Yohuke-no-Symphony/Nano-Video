using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>读取工程并记录需确认的离线素材。确认前不刷新元数据，也不生成脚本工程。</summary>
public sealed class ProjectOpenPlan
{
    private ProjectOpenPlan(ProjectFile file)
    {
        File = file;
        Missing = MissingMedia(file);
    }

    public ProjectFile File { get; }
    public ProjectAsset[] Missing { get; }

    public static ProjectOpenPlan Read(string path) => new(ProjectStore.Open(path));

    public ProjectFile Complete(bool refresh)
    {
        if (TimelineFiles.HasExternalChanges(File) ||
            !Missing.SequenceEqual(MissingMedia(File)))
        {
            throw new IOException(LanguageCatalog.Get("OpenProjectChanged"));
        }
        return refresh && File.Document.TimelineFiles.Length != 0 ? AssetDisk.Refresh(File) : File;
    }

    private static ProjectAsset[] MissingMedia(ProjectFile file) =>
        file.Document.Assets.Where(asset => !System.IO.File.Exists(AssetCatalog.Resolve(file, asset))).ToArray();
}
