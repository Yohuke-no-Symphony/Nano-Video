using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    /// <summary>Validates historical dependencies and creates an independent read-only copy of the design. Reading grants no permission to execute scripts.</summary>
    public async Task<VersionSnapshot> OpenAsync(string versionId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var access = Access(write: false);
        var manifest = await ReadManifestAsync(versionId, token).ConfigureAwait(false);
        return await MaterializeAsync(manifest.Restore(), versionId, manifest.Dependencies, token).ConfigureAwait(false);
    }

    /// <summary>Resolves the active design and its dependencies without writing a snapshot.</summary>
    public ProjectDocument ActiveDocument(CancellationToken token = default)
    {
        return VersionScope.Capture(project, token: token).Document;
    }

    /// <summary>Freezes the current design for the queue without creating a persistent version or reference.</summary>
    public Task<VersionSnapshot> FreezeAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return MaterializeAsync(ActiveDocument(token), null, null, token);
    }

    /// <summary>Freezes queue snapshots using the renderer's texture dependencies for active material variants.</summary>
    public Task<VersionSnapshot> FreezeAsync(Func<MaterialAsset, MaterialInstance[], IEnumerable<Guid>> activeTextures,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return MaterializeAsync(VersionScope.Capture(project, activeTextures, token).Document, null, null, token);
    }

    private async Task<VersionSnapshot> MaterializeAsync(ProjectDocument document, string? versionId,
        VersionDependency[]? dependencies, CancellationToken token)
    {
        document = LegacyRigAssets.Restore(document);
        var stored = dependencies?.ToDictionary(item => item.Id);
        var directory = Checked(Path.Combine(Folder("queue"), Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        try
        {
            var inputs = new HashSet<string>(StringComparer.Ordinal) { project.Path };
            inputs.UnionWith(project.Document.Assets.Select(asset => AssetCatalog.Resolve(project, asset)));
            foreach (var item in VersionSource.Enumerate(document))
            {
                token.ThrowIfCancellationRequested();
                if (item.Path.Length == 0 && item.Content is not null)
                {
                    if (stored is not null)
                    {
                        await CheckAsync(stored[item.Id], StoredPath(stored[item.Id]), token).ConfigureAwait(false);
                    }
                    continue;
                }
                var relative = item.Path;
                var destination = AssetDisk.Resolve(directory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                inputs.Add(AssetDisk.Resolve(project.DirectoryPath, item.Path));
                if (stored is null)
                {
                    await item.SaveAsync(project.DirectoryPath, destination, project.Document, token).ConfigureAwait(false);
                }
                else
                {
                    var dependency = stored[item.Id];
                    var source = StoredPath(dependency);
                    if (!File.Exists(source))
                    {
                        throw new InvalidDataException(LanguageCatalog.Format(
                            "VersionIntegrity", item.Path));
                    }
                    // Check the bytes that the queued task actually owns.
                    await Task.Run(() => AssetCopy.Create(source, destination, token), token).ConfigureAwait(false);
                    await CheckAsync(dependency, destination, token).ConfigureAwait(false);
                }
            }
            var assets = document.Assets.Select(asset => asset with
            {
                Fingerprint = AssetDisk.Stamp(AssetDisk.Resolve(directory, asset.Path))
            }).ToArray();
            var snapshot = new ProjectFile(Path.Combine(directory, "snapshot.nvproj"), document with { Assets = assets }).WithSnapshotCache();
            AssetDatabase.ValidateIndex(snapshot, checkDisk: false);
            token.ThrowIfCancellationRequested();
            JsonFile.Write(snapshot.Path, snapshot.Document, overwrite: false);
            return new(snapshot, [.. inputs], versionId, project with { Document = document });
        }
        catch
        {
            Directory.Delete(Checked(directory), recursive: true);
            throw;
        }
    }
}
