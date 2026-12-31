using System.Security.Cryptography;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

internal static class AssetImportStore
{
    internal static async Task UpdateAsync(ProjectFile file, ImportBatch batch, ImportBatch? previousBatch,
        IReadOnlySet<Guid>? force,
        HashSet<Guid> prepared, Action<double, int, string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(Path.GetFullPath(file.Path))!;
        var document = batch.Apply(file.Document);
        var items = AssetDatabase.DescribeAssets(document).Where(a => a.Id != AssetFolders.Root).ToArray();
        var index = new AssetImportIndex(directory, document, items);
        var media = document.Assets.ToDictionary(a => a.Id);
        var records = new Dictionary<Guid, AssetImportRecord>();
        var dirty = new HashSet<Guid>();
        for (var i = 0; i < items.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var asset = items[i];
            var id = asset.Id;
            var parent = asset.ParentAssetId ?? id;
            progress?.Invoke(i, items.Length, asset.Path ?? asset.Name);
            if (batch.FailedSources.Contains(parent))
            {
                continue;
            }
            try
            {
                var previous = index.Previous(id);
                var forced = force?.Contains(AssetFolders.Root) == true || force?.Contains(id) == true ||
                    force?.Contains(parent) == true;
                var path = asset.Path is null || asset.ParentAssetId.HasValue && !AssetDisk.IsImportOutput(asset.Path)
                    ? null : AssetDisk.Resolve(directory, asset.Path);
                var stamp = File.Exists(path) ? AssetDisk.Stamp(path) : null;
                string? hash = null;
                if (stamp is not null)
                {
                    // A new session, disk refresh or explicit reimport always verifies the source bytes.
                    hash = !forced && previousBatch is not null && previousBatch.MediaHashes.TryGetValue(path!, out var last)
                        && last.Stamp == stamp ? last.Hash : await HashAsync(path!, token).ConfigureAwait(false);
                    if (media.ContainsKey(id))
                    {
                        batch.MediaHashes[path!] = (stamp, hash);
                    }
                }
                var metadata = MetadataHash(directory, asset);
                var receipt = batch.Results.GetValueOrDefault(id);
                var same = !forced && previous is not null && previous.Asset == asset && previous.SourceHash == hash &&
                    previous.MetadataHash == metadata && previous.ReferenceKey == index.Key(id) &&
                    previous.ImporterKey == receipt?.Recipe && MediaArtifacts.Valid(directory, previous.Artifacts);
                if (same)
                {
                    records.Add(id, previous!);
                    continue;
                }
                var refs = asset.Type == AssetType.Folder ||
                    media.GetValueOrDefault(id) is { Origin: null, Icon: null }
                    ? [] : index.References(asset, force: true);
                var dependencies = refs.Concat(receipt?.Dependencies.Keys.AsEnumerable() ?? [])
                    .Where(other => other != id).Distinct().ToDictionary(other => other, _ => Guid.Empty);
                if (stamp is not null && media.TryGetValue(id, out var source) && !prepared.Contains(id) &&
                    (source.Kind == AssetKind.Midi || receipt is null ||
                        !receipt.Assets.Any(a => a.Origin?.Main == true) && !receipt.Resources.Any(r => r.Origin?.Main == true)))
                {
                    await MediaImporter.PrepareAsync(directory, source, path!, token, forced).ConfigureAwait(false);
                }
                if (stamp is not null && stamp != AssetDisk.Stamp(path!))
                {
                    throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", asset.Path!));
                }
                records.Add(id, new(asset, index.Key(id), refs, hash, metadata, receipt?.Recipe, dependencies, []));
                dirty.Add(id);
            }
            catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
            {
                batch.FailedSources.Add(id);
                batch.Failures.Add($"{asset.Path ?? asset.Name} · {error.Message}");
            }
        }
        ExpandDependencies(records, dirty);
        MediaArtifacts.Collect(directory, records, dirty, media);
        foreach (var id in dirty)
        {
            token.ThrowIfCancellationRequested();
            var record = records[id];
            foreach (var dependency in record.Dependencies.Keys)
            {
                record.Dependencies[dependency] = records.GetValueOrDefault(dependency)?.Generation ?? Guid.Empty;
            }
            await record.SaveAsync(directory, token).ConfigureAwait(false);
            batch.RebuiltAssets++;
        }
        batch.ReusedAssets = records.Count - dirty.Count;
        if (batch.Errors.Count == 0 && File.Exists(file.Path) &&
            !Directory.EnumerateFiles(directory, "*.nvproj").Skip(1).Any())
        {
            Prune(directory, records, token);
        }
        progress?.Invoke(items.Length, items.Length, "");
    }

    private static void ExpandDependencies(Dictionary<Guid, AssetImportRecord> records, HashSet<Guid> dirty)
    {
        // Generations detect interrupted publications. A reverse traversal also handles cyclic references.
        var dependents = records.Values.SelectMany(r => r.Dependencies.Keys.Select(id => (id, r.Asset.Id)))
            .ToLookup(pair => pair.id, pair => pair.Id);
        var queue = new Queue<Guid>(records.Values.Where(r => r.Dependencies.Any(d =>
            (records.GetValueOrDefault(d.Key)?.Generation ?? Guid.Empty) != d.Value)).Select(r => r.Asset.Id));
        foreach (var id in dirty)
        {
            foreach (var dependent in dependents[id])
            {
                queue.Enqueue(dependent);
            }
        }
        while (queue.TryDequeue(out var id))
        {
            if (!dirty.Add(id))
            {
                continue;
            }
            records[id] = records[id] with { Generation = Guid.NewGuid(), Checksum = "" };
            foreach (var dependent in dependents[id])
            {
                queue.Enqueue(dependent);
            }
        }
    }

    internal static string? MetadataHash(string directory, AssetInfo asset)
    {
        if (asset.Path is null || asset.ParentAssetId.HasValue || asset.Id == AssetFolders.Root)
        {
            return null;
        }
        var path = AssetDisk.Resolve(directory, asset.Path) + ".meta";
        AssetDisk.CheckPath(directory, path);
        if (!File.Exists(path))
        {
            return null;
        }
        using var input = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }

    private static void Prune(string directory, Dictionary<Guid, AssetImportRecord> records, CancellationToken token)
    {
        var root = ProjectCache.Resolve(directory, ProjectCache.ASSET_DATABASE);
        if (!Directory.Exists(root))
        {
            return;
        }
        var deleted = new List<AssetImportRecord>();
        foreach (var path in Directory.EnumerateFiles(root, "*.json"))
        {
            token.ThrowIfCancellationRequested();
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id) &&
                !records.ContainsKey(id) && AssetImportRecord.Read(directory, id) is { } previous)
            {
                deleted.Add(previous);
            }
        }
        if (deleted.Count == 0)
        {
            return;
        }
        var scripts = deleted.Where(r => r.Asset.Type == AssetType.Script).Select(r => r.Asset.Id).ToHashSet();
        if (scripts.Count != 0)
        {
            ProjectScripts.PruneDeletedScripts(directory, scripts, token);
        }
        var active = records.Values.Select(r => r.Asset.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var artifacts = records.Values.SelectMany(r => r.Artifacts.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var old in deleted)
        {
            token.ThrowIfCancellationRequested();
            var id = old.Asset.Id;
            var receipts = ProjectCache.Resolve(directory, ProjectCache.IMPORTED, $"{id:N}");
            if (Directory.Exists(receipts))
            {
                foreach (var path in Directory.EnumerateFiles(receipts, "*.json"))
                {
                    var name = Path.GetFileNameWithoutExtension(path);
                    if (name.Length == 64 && name.All(char.IsAsciiHexDigit) && new FileInfo(path).LinkTarget is null)
                    {
                        File.Delete(path);
                    }
                }
            }
            if (old.Asset is { ParentAssetId: not null, Path: { } relative } && !active.Contains(relative) &&
                old.SourceHash is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit) &&
                string.Equals(Path.ChangeExtension(relative, null), $"Assets/.nvimport-{id:N}-{hash}", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(AssetDisk.Resolve(directory, relative));
            }
            MediaArtifacts.Prune(directory, old, artifacts);
            File.Delete(AssetImportRecord.Location(directory, id));
        }
    }
}
