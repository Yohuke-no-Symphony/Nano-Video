using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Reads the project and records offline media for confirmation. Defers metadata refresh and script project generation until confirmation.</summary>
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
        file.Document.Assets.Where(asset => asset.Origin is null && !System.IO.File.Exists(AssetCatalog.Resolve(file, asset))).ToArray();
}
