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

    public static ProjectOpenPlan Read(string path) => Read(path, default, null);

    public static ProjectOpenPlan Read(string path, CancellationToken token, Action<int, int, string>? progress) =>
        new(ProjectStore.Open(path, token, progress));

    public ProjectFile Complete(bool refresh) => Complete(refresh, null);

    public ProjectFile Complete(bool refresh, Action<int, int, string>? progress)
    {
        if (TimelineFiles.HasExternalChanges(File) ||
            !Missing.SequenceEqual(MissingMedia(File)))
        {
            throw new IOException(LanguageCatalog.Get("OpenProjectChanged"));
        }
        var restored = ProjectCacheUpgrade.Apply(File);
        if (File.Document.TimelineFiles.Length == 0)
        {
            return File;
        }
        if (refresh)
        {
            return AssetDatabase.Refresh(File, reloadDocuments: true, metadataCreated: null, progress);
        }
        return restored ? AssetDatabase.Load(File, default, progress) : File;
    }

    private static ProjectAsset[] MissingMedia(ProjectFile file) =>
        file.Document.Assets.Where(asset => asset.Origin is null && !System.IO.File.Exists(AssetCatalog.Resolve(file, asset))).ToArray();
}
