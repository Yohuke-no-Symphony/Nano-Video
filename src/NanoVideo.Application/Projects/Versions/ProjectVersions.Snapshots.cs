using System.Diagnostics;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    /// <summary>Validates historical dependencies and creates an independent read-only copy of the design. Reading grants no permission to execute scripts.</summary>
    public async Task<VersionSnapshot> OpenAsync(string versionId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var started = Stopwatch.GetTimestamp();
        using var access = Access(write: false);
        var manifest = await ReadManifestAsync(versionId, token).ConfigureAwait(false);
        return await MaterializeAsync(manifest.Restore(), versionId, manifest.Dependencies, started, token).ConfigureAwait(false);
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
        var started = Stopwatch.GetTimestamp();
        return MaterializeAsync(ActiveDocument(token), null, null, started, token);
    }

    /// <summary>Freezes queue snapshots using the renderer's texture dependencies for active material variants.</summary>
    public Task<VersionSnapshot> FreezeAsync(Func<MaterialAsset, MaterialInstance[], IEnumerable<Guid>> activeTextures,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var started = Stopwatch.GetTimestamp();
        return MaterializeAsync(VersionScope.Capture(project, activeTextures, token).Document, null, null, started, token);
    }

    private async Task<VersionSnapshot> MaterializeAsync(ProjectDocument document, string? versionId,
        VersionDependency[]? dependencies, long started, CancellationToken token)
    {
        var captured = Stopwatch.GetTimestamp();
        var profile = new VersionFreezeProfile { DependenciesMs = Stopwatch.GetElapsedTime(started, captured).TotalMilliseconds };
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
                        var verify = Stopwatch.GetTimestamp();
                        await CheckAsync(stored[item.Id], StoredPath(stored[item.Id]), token).ConfigureAwait(false);
                        profile.VerifyMs += Stopwatch.GetElapsedTime(verify).TotalMilliseconds;
                    }
                    continue;
                }
                var relative = item.Path;
                var destination = AssetDisk.Resolve(directory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                inputs.Add(AssetDisk.Resolve(project.DirectoryPath, item.Path));
                var transfer = Stopwatch.GetTimestamp();
                bool? cloned;
                if (stored is null)
                {
                    cloned = await item.SaveAsync(project.DirectoryPath, destination, project.Document, token).ConfigureAwait(false);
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
                    cloned = await Task.Run(() => AssetCopy.Create(source, destination, token), token).ConfigureAwait(false);
                }
                if (cloned == true)
                {
                    profile.ClonedFiles++;
                    profile.CloneMs += Stopwatch.GetElapsedTime(transfer).TotalMilliseconds;
                }
                else if (cloned == false)
                {
                    profile.CopiedFiles++;
                    profile.CopyMs += Stopwatch.GetElapsedTime(transfer).TotalMilliseconds;
                }
                if (stored is not null)
                {
                    var verify = Stopwatch.GetTimestamp();
                    await CheckAsync(stored[item.Id], destination, token).ConfigureAwait(false);
                    profile.VerifyMs += Stopwatch.GetElapsedTime(verify).TotalMilliseconds;
                }
            }
            var assets = document.Assets.Select(asset => asset with
            {
                Fingerprint = AssetDisk.Stamp(AssetDisk.Resolve(directory, asset.Path))
            }).ToArray();
            var snapshot = new ProjectFile(Path.Combine(directory, "snapshot.nvproj"), document with { Assets = assets }).WithSnapshotCache();
            var collected = Stopwatch.GetTimestamp();
            AssetDatabase.ValidateIndex(snapshot, checkDisk: false);
            token.ThrowIfCancellationRequested();
            var serialize = Stopwatch.GetTimestamp();
            JsonFile.Write(snapshot.Path, snapshot.Document, overwrite: false);
            var written = Stopwatch.GetTimestamp();
            var result = new VersionSnapshot(snapshot, [.. inputs], versionId, project with { Document = document }, profile);
            profile.MaterializeMs = Stopwatch.GetElapsedTime(captured, collected).TotalMilliseconds - profile.VerifyMs;
            profile.SerializeMs = Stopwatch.GetElapsedTime(serialize, written).TotalMilliseconds;
            profile.VerifyMs += Stopwatch.GetElapsedTime(collected, serialize).TotalMilliseconds +
                Stopwatch.GetElapsedTime(written).TotalMilliseconds;
            return result;
        }
        catch
        {
            Directory.Delete(Checked(directory), recursive: true);
            throw;
        }
    }
}
