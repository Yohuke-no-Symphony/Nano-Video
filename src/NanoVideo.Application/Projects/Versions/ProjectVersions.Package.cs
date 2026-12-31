using System.IO.Compression;
using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    private static string PackageManifest(string id) => $"versions/manifests/{id}.json";
    private static string PackageObject(string hash) => $"versions/objects/{hash}.blob";

    internal void ExportBases(ZipArchive archive, IEnumerable<TimelineDocument> timelines, CancellationToken token)
    {
        var variants = timelines.Where(item => item.Variant != null).ToArray();
        if (variants.Length == 0)
        {
            return;
        }
        if (!Directory.Exists(root))
        {
            throw AssetPackage.Missing(variants[0].Variant!.BaseVersion);
        }
        using var access = Access(write: false);
        var written = new HashSet<string>();
        Walk(variants, id =>
        {
            var manifest = ReadManifest(id);
            Write(PackageManifest(id), ExistingManifest(id), id);
            foreach (var dependency in manifest.Dependencies)
            {
                if (written.Add(dependency.Hash))
                {
                    Write(PackageObject(dependency.Hash), ObjectPath(dependency.Hash), dependency.Hash);
                }
            }
            return manifest;
        }, token);

        void Write(string entry, string path, string expected)
        {
            if (!File.Exists(path))
            {
                throw AssetPackage.Missing(entry);
            }
            using var input = File.OpenRead(path);
            using var output = archive.CreateEntry(entry, CompressionLevel.Fastest).Open();
            if (AssetPackage.Copy(input, output, token) != expected)
            {
                throw Invalid(expected);
            }
        }
    }

    internal static (int Entries, bool ContainsCode) ValidateBases(ZipArchive archive, TimelineDocument[] timelines, CancellationToken token)
    {
        var hashes = new HashSet<string>();
        var manifests = Walk(timelines, id =>
        {
            var manifest = ReadPackageManifest(archive, id, token);
            foreach (var item in manifest.Dependencies)
            {
                var entry = Entry(archive, PackageObject(item.Hash));
                if (entry.Length != item.Length)
                {
                    throw Invalid(item.Path);
                }
                if (hashes.Add(item.Hash))
                {
                    using var input = entry.Open();
                    if (AssetPackage.Copy(input, Stream.Null, token) != item.Hash)
                    {
                        throw Invalid(item.Hash);
                    }
                }
            }
            return manifest;
        }, token);
        var containsCode = manifests.Values.Any(manifest => manifest.Document.Scripts.Any(script => script.Kind != "Shader") ||
            manifest.Document.Resources.Any(ScriptAssemblyPlan.IsInput));
        return (manifests.Count + hashes.Count, containsCode);
    }

    private static ZipArchiveEntry Entry(ZipArchive archive, string path) =>
        archive.GetEntry(path) ?? throw AssetPackage.Missing(path);

    private static VersionManifest ReadPackageManifest(ZipArchive archive, string id, CancellationToken token)
    {
        using var stream = Entry(archive, PackageManifest(id)).Open();
        using var bytes = new MemoryStream();
        if (AssetPackage.Copy(stream, bytes, token) != id)
        {
            throw Invalid(id);
        }
        return Decode(id, bytes.ToArray());
    }

    private static Dictionary<string, VersionManifest> Walk(IEnumerable<TimelineDocument> timelines,
        Func<string, VersionManifest> read, CancellationToken token)
    {
        var result = new Dictionary<string, VersionManifest>();
        var pending = new Queue<CompositionVariant>(timelines.Select(t => t.Variant).OfType<CompositionVariant>());
        while (pending.TryDequeue(out var lineage))
        {
            token.ThrowIfCancellationRequested();
            foreach (var id in lineage.Unmatched.Select(item => item.BaseVersion).Prepend(lineage.BaseVersion))
            {
                if (!IsDigest(id))
                {
                    throw Invalid(id);
                }
                if (!result.TryGetValue(id, out var manifest))
                {
                    manifest = read(id);
                    result.Add(id, manifest);
                    foreach (var inner in manifest.Document.Timelines.Select(t => t.Variant).OfType<CompositionVariant>())
                    {
                        pending.Enqueue(inner);
                    }
                }
                if (manifest.Document.TimelineId != lineage.SourceId)
                {
                    throw Invalid(id);
                }
            }
        }
        return result;
    }

    internal void ImportBases(ZipArchive archive, TimelineDocument[] selection, AssetPackageMap mapping,
        ProjectWritePlan plan, CancellationToken token)
    {
        var variants = selection.Where(t => t.Variant != null).ToArray();
        if (variants.Length == 0)
        {
            return;
        }
        var manifests = Walk(variants, id => ReadPackageManifest(archive, id, token), token);
        // Rebuild parents only after their child baselines have been assigned final content IDs.
        var completed = mapping.Versions;
        var active = new HashSet<string>();
        foreach (var id in manifests.Keys)
        {
            Store(id);
        }
        _ = plan.Watch(IndexPath);
        var references = ReadReferences();
        foreach (var timeline in variants)
        {
            var id = mapping.Id(timeline.Id);
            var lineage = timeline.Variant!;
            references[CompositionVariants.BaseReference(id)] = completed[lineage.BaseVersion];
            foreach (var edit in lineage.Unmatched)
            {
                var version = completed[edit.BaseVersion];
                references[CompositionVariants.UnmatchedReference(id, version)] = version;
            }
        }
        plan.WriteJson(IndexPath, references);

        void Store(string id)
        {
            token.ThrowIfCancellationRequested();
            if (completed.ContainsKey(id))
            {
                return;
            }
            if (!active.Add(id))
            {
                throw Invalid(id);
            }
            var original = manifests[id];
            foreach (var child in Bases(original.Document))
            {
                Store(child);
            }
            var next = id;
            if (mapping.HasCopies)
            {
                var document = mapping.Baseline(original.Restore());
                var originalIds = original.Dependencies.ToDictionary(item => mapping.Id(item.Id));
                var dependencies = new List<VersionDependency>();
                foreach (var item in VersionSource.Enumerate(document))
                {
                    if (item.Content is null)
                    {
                        var blob = originalIds[item.Id];
                        SaveBlob(blob);
                        dependencies.Add(blob with { Id = item.Id, Path = item.Path });
                    }
                    else
                    {
                        var bytes = item.BytesAsync(null, token).GetAwaiter().GetResult();
                        var hash = Digest(bytes);
                        using var content = new MemoryStream(bytes, writable: false);
                        Stage(PackageObject(hash), hash, content);
                        dependencies.Add(new(item.Id, item.Kind, item.Path, hash, bytes.LongLength));
                    }
                }
                var manifest = new VersionManifest(document, document.Graph, [.. dependencies]);
                var serialized = JsonSerializer.SerializeToUtf8Bytes(manifest);
                next = Digest(serialized);
                _ = Decode(next, serialized);
                using var data = new MemoryStream(serialized, writable: false);
                Stage(PackageManifest(next), next, data);
            }
            else
            {
                foreach (var item in original.Dependencies)
                {
                    SaveBlob(item);
                }
                using var data = Entry(archive, PackageManifest(id)).Open();
                Stage(PackageManifest(id), id, data);
            }
            completed.Add(id, next);
            active.Remove(id);
        }

        void SaveBlob(VersionDependency item)
        {
            using var input = Entry(archive, PackageObject(item.Hash)).Open();
            Stage(PackageObject(item.Hash), item.Hash, input);
        }

        void Stage(string relative, string digest, Stream input) =>
            plan.StageVersionFile(Checked(Path.Combine(project.DirectoryPath, relative)), digest, input);
    }
}
