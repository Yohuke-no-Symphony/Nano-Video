using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed record ProjectFile(string Path, ProjectDocument Document)
{
    public string DirectoryPath => System.IO.Path.GetDirectoryName(Path)!;
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ManifestRevision { get; init; }

    // Until a complete save, legacy files remain on disk and the extracted resources exist only in memory.
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyDictionary<Guid, ProjectResource>? PendingRigFiles { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string CacheProjectDirectory => cacheProjectDirectory ?? DirectoryPath;
    private readonly string? cacheProjectDirectory;

    private ProjectFile(ProjectFile snapshot, string cacheDirectory) : this(snapshot.Path, snapshot.Document)
    {
        cacheProjectDirectory = cacheDirectory;
        ManifestRevision = snapshot.ManifestRevision;
    }

    /// <summary>Share derived data for queued versions while keeping every input inside the frozen snapshot.</summary>
    public ProjectFile WithSnapshotCache()
    {
        var directory = new DirectoryInfo(DirectoryPath);
        if (System.IO.Path.GetFileName(Path) != "snapshot.nvproj" || !Guid.TryParseExact(directory.Name, "N", out _) ||
            directory.Parent is not { Name: "queue", Parent: { Name: "versions", Parent: { } owner } })
        {
            return this;
        }
        AssetDisk.CheckPath(owner.FullName, Path);
        _ = ProjectCache.Resolve(owner.FullName);
        return new(this, owner.FullName);
    }
}
