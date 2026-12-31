using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

// Collect verifiable stable IDs during the scan. Write missing .meta files only after every file passes validation.
internal sealed class AssetScan
{
    // A reference is reusable only after a successful typed read. Never retain mutable graphs or sequences here.
    private static readonly ConditionalWeakTable<FileReference, Type> parsed = new();
    private readonly ProjectFile file;
    private readonly Dictionary<string, AssetMetadata> known;
    private readonly Dictionary<Guid, string> kinds;
    private readonly Dictionary<string, Guid> folders = new(StringComparer.OrdinalIgnoreCase) { ["Assets"] = AssetFolders.Root };
    private readonly List<AssetFolder> directories = [];
    private readonly Dictionary<Guid, ProjectAsset> assets;
    private readonly Dictionary<Guid, ScriptAsset> scripts;
    private readonly Dictionary<Guid, ProjectResource> resources;
    private readonly ILookup<Guid, ProjectResource> members;
    private readonly Dictionary<Guid, TimelineDocument> timelines;
    private readonly Dictionary<Guid, GraphAsset> graphs;
    private readonly Dictionary<Guid, FileReference> references = [];
    private readonly HashSet<Guid> scanned = [];
    private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AssetMetadata> metadata = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, string> owners = [];
    private readonly Dictionary<string, string> sources = [];
    private readonly Dictionary<string, Guid> recovered = [];
    private ProjectDocument document;

    internal AssetScan(ProjectFile file)
    {
        this.file = file;
        document = file.Document;
        known = AssetDatabase.ValidateIndex(file, checkDisk: false);
        kinds = known.Values.ToDictionary(item => item.Id, item => item.Kind);
        assets = document.Assets.ToDictionary(item => item.Id);
        scripts = document.Scripts.ToDictionary(item => item.Id);
        resources = document.Resources.Where(item => item.SubAsset is null).ToDictionary(item => item.Id);
        members = document.Resources.Where(r => r.SubAsset is not null).ToLookup(r => r.SubAsset!.ParentId);
        timelines = document.Timelines.ToDictionary(item => item.Id);
        graphs = document.Graphs.ToDictionary(item => item.Id);
    }

    internal ProjectFile Run(bool opening, bool reloadDocuments, CancellationToken token = default,
        Action<int, int, string>? progress = null)
    {
        var root = Path.Combine(file.DirectoryPath, "Assets");
        AssetDisk.CheckPath(file.DirectoryPath, root);
        if (Directory.Exists(root))
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden,
                IgnoreInaccessible = false
            };
            foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", options))
            {
                token.ThrowIfCancellationRequested();
                var relative = AssetDisk.Relative(file, path);
                if (AssetDisk.IsImportOutput(relative) || relative.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!paths.Add(relative))
                {
                    throw AssetMetadata.Invalid(relative);
                }
                if (AssetMetadata.Read(file.DirectoryPath, path) is { } meta)
                {
                    if (!owners.TryAdd(meta.Id, relative))
                    {
                        throw AssetMetadata.Invalid(relative);
                    }
                    metadata[relative] = meta;
                }
            }
        }
        FindMoves();
        if (!reloadDocuments)
        {
            foreach (var reference in document.TimelineFiles.Concat(document.GraphFiles))
            {
                references.TryAdd(reference.Id, reference);
            }
        }
        var count = 0;
        foreach (var relative in paths.Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            progress?.Invoke(++count, paths.Count, relative);
            var path = AssetDisk.Resolve(file.DirectoryPath, relative);
            var parent = folders[Path.GetDirectoryName(relative)!.Replace('\\', '/')];
            if (Directory.Exists(path))
            {
                var id = Identify(relative, "Folder");
                folders.Add(relative, id);
                directories.Add(new(id, parent, Path.GetFileName(path)));
                continue;
            }
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var name = Path.GetFileNameWithoutExtension(path);
            if (extension == ".nvtimeline")
            {
                var timeline = ReadDocument(relative, path, timelines, t => t.Id, reloadDocuments);
                var id = Identify(relative, "Timeline", timeline.Id);
                if (!opening || kinds.ContainsKey(id))
                {
                    var current = !reloadDocuments ? timelines.GetValueOrDefault(id) ?? timeline : timeline;
                    timelines[id] = current with { Name = name, Path = relative };
                }
            }
            else if (extension == ".nvgraph")
            {
                var graph = ReadDocument(relative, path, graphs, g => g.Id, reloadDocuments);
                var id = Identify(relative, "Graph", graph.Id);
                if (!opening || kinds.ContainsKey(id))
                {
                    var current = !reloadDocuments ? graphs.GetValueOrDefault(id) ?? graph : graph;
                    graphs[id] = current with { Name = name, Path = relative };
                }
            }
            else if (extension is ".cs" or ".hlsl")
            {
                ReadScript(relative, path, extension == ".hlsl", parent, opening);
            }
            else if (MediaKind(path, out var icon) is { } kind)
            {
                var id = Identify(relative, "Media");
                if (!opening || kinds.ContainsKey(id))
                {
                    var asset = assets.GetValueOrDefault(id) ?? new(id, kind, relative);
                    if (asset.Kind != kind)
                    {
                        throw AssetMetadata.Invalid(relative);
                    }
                    if ((opening || reloadDocuments || !assets.ContainsKey(id)) && metadata.TryGetValue(relative, out var settings))
                    {
                        asset = asset with { ImportProfile = settings.ImportProfile, ImportSettings = settings.ImportSettings };
                    }
                    assets[id] = asset with { Path = relative, Fingerprint = AssetDisk.Stamp(path), Icon = icon };
                    document = document with { AssetFolderIds = document.AssetFolderIds.SetItem(id, parent) };
                }
            }
            else
            {
                ReadResource(relative, path, opening, reloadDocuments);
            }
        }
        foreach (var resource in resources.Values.Where(r => r.Origin is not null).ToArray())
        {
            var path = AssetDisk.Resolve(file.DirectoryPath, resource.Path);
            if (!File.Exists(path))
            {
                continue;
            }
            // An invalid generated document is a cache miss. Never feed its bytes to the project parser.
            var bytes = File.ReadAllBytes(path);
            if (resource.Revision is not null &&
                Convert.ToHexString(SHA256.HashData(bytes)) != resource.Revision)
            {
                continue;
            }
            scanned.Add(resource.Id);
            resources[resource.Id] = resource with { Source = ScriptFiles.utf8.GetString(bytes), Missing = false };
        }
        foreach (var group in members.Where(group => !scanned.Contains(group.Key)))
        {
            foreach (var child in group)
            {
                resources.TryAdd(child.Id, child);
            }
        }
        return Finish(opening, reloadDocuments);
    }

    private T ReadDocument<T>(string relative, string path, Dictionary<Guid, T> current, Func<T, Guid> key,
        bool reloadDocuments) where T : class
    {
        using var input = File.OpenRead(path);
        // Non-reloading scans preserve edits and only need the embedded ID to validate the index and sidecar.
        if (!reloadDocuments && known.TryGetValue(relative, out var item) &&
            current.TryGetValue(item.Id, out var edited) && references.TryGetValue(item.Id, out var reference) &&
            parsed.TryGetValue(reference, out var type) && type == typeof(T))
        {
            if (reference.Revision == Convert.ToHexString(SHA256.HashData(input)))
            {
                return edited;
            }
            input.Position = 0;
        }

        // Index exactly the bytes consumed by the parser, even if the file is replaced during the scan.
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(input, hash, CryptoStreamMode.Read);
        var value = JsonFile.Read<T>(stream);
        var id = key(value);
        var revision = Convert.ToHexString(hash.Hash!);
        if (reloadDocuments)
        {
            var loaded = new FileReference(id, relative) { Revision = revision };
            references[id] = loaded;
            parsed.Add(loaded, typeof(T));
        }
        else if (references.TryGetValue(id, out var saved) && saved.Revision == revision)
        {
            parsed.TryAdd(saved, typeof(T));
        }
        return value;
    }

    private ProjectFile Finish(bool opening, bool reloadDocuments)
    {
        if (opening && document.TimelineFiles.FirstOrDefault(t => !scanned.Contains(t.Id)) is { } missing)
        {
            throw new FileNotFoundException(LanguageCatalog.Format("ProjectReferenceFileMissing", missing.Path), missing.Path);
        }
        if (reloadDocuments && document.TimelineFiles.Length > 0)
        {
            var order = document.TimelineFiles.Select((t, i) => (t.Id, i)).ToDictionary(t => t.Id, t => t.i);
            var ordered = timelines.Values.Where(t => scanned.Contains(t.Id))
                .OrderBy(t => order.GetValueOrDefault(t.Id, int.MaxValue)).ToArray();
            if (ordered.Length == 0)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ProjectInvalidAssetIndex"));
            }
            var active = ordered.Any(t => t.Id == document.TimelineId) ? document.TimelineId : ordered[0].Id;
            var graphOrder = document.GraphFiles.Select((g, i) => (g.Id, i)).ToDictionary(g => g.Id, g => g.i);
            document = TimelineFiles.Activate(document with
            {
                Timelines = ordered,
                Graphs = graphs.Values.Where(g => scanned.Contains(g.Id))
                    .OrderBy(g => graphOrder.GetValueOrDefault(g.Id, int.MaxValue)).ToArray()
            }, active);
            document = document with
            {
                TimelineFiles = document.Timelines.Select(t => references[t.Id]).ToArray(),
                GraphFiles = document.Graphs.Select(g => references[g.Id]).ToArray()
            };
        }
        else
        {
            document = document with { Timelines = [.. timelines.Values], Graphs = [.. graphs.Values] };
            directories.AddRange(document.Folders.Where(f => !scanned.Contains(f.Id)));
        }
        document = AssetFolders.Prune(document with
        {
            Folders = [.. directories], Assets = [.. assets.Values],
            Scripts = scripts.Values.Select(s => s.Path is not null && !scanned.Contains(s.Id) ? s with { Missing = true } : s).ToArray(),
            Resources = resources.Values.Select(r => !scanned.Contains(r.Id) ? r with { Missing = true } : r).ToArray()
        });
        ProjectReferences.ValidateGraphFiles(document.Graphs);
        CompositionGraph.Validate(document);
        return file with { Document = document };
    }

    // If the .meta file stayed behind, restore the ID only when the original path is gone and both sides match uniquely.
    private void FindMoves()
    {
        var missing = new List<(Guid Id, string Key)>();
        foreach (var (relative, item) in known)
        {
            if (AssetDisk.IsImportOutput(relative) || paths.Contains(relative) || owners.ContainsKey(item.Id))
            {
                continue;
            }
            var revision = item.Kind switch
            {
                "Script" or "Shader" => scripts[item.Id].SourceHash,
                "Media" => assets[item.Id].Fingerprint,
                "Resource" => resources[item.Id].Revision,
                _ => null
            };
            if (revision is not null)
            {
                missing.Add((item.Id, Path.GetExtension(relative).ToLowerInvariant() + revision));
            }
        }
        if (missing.Count == 0)
        {
            return;
        }
        var files = new List<(string Path, string Key)>();
        foreach (var relative in paths.Where(p => !known.ContainsKey(p) && !metadata.ContainsKey(p)))
        {
            var path = AssetDisk.Resolve(file.DirectoryPath, relative);
            if (!File.Exists(path))
            {
                continue;
            }
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var revision = extension is ".cs" or ".hlsl" || ProjectResource.IsTextExtension(extension)
                ? ScriptFiles.Hash(ReadSource(path)) : AssetDisk.Stamp(path);
            files.Add((relative, extension + revision));
        }
        var candidates = files.ToLookup(f => f.Key);
        foreach (var group in missing.GroupBy(m => m.Key))
        {
            if (group.Count() == 1 && candidates[group.Key].Count() == 1)
            {
                recovered[candidates[group.Key].Single().Path] = group.Single().Id;
            }
        }
    }

    private Guid Identify(string relative, string kind, Guid? embedded = null)
    {
        var meta = metadata.GetValueOrDefault(relative);
        var previous = known.GetValueOrDefault(relative);
        if (previous is not null && owners.TryGetValue(previous.Id, out var moved) && moved != relative)
        {
            previous = null;
        }
        var id = meta?.Id ?? embedded ?? previous?.Id ??
            (recovered.TryGetValue(relative, out var match) ? match : Guid.NewGuid());
        if (id == Guid.Empty || id == AssetFolders.Root || !scanned.Add(id) ||
            embedded.HasValue && embedded != id || meta is not null && meta.Kind != kind ||
            previous is not null && previous.Id != id || kinds.TryGetValue(id, out var expected) && expected != kind)
        {
            throw AssetMetadata.Invalid(relative);
        }
        return id;
    }

    private void ReadScript(string relative, string path, bool shader, Guid parent, bool opening)
    {
        var id = Identify(relative, shader ? "Shader" : "Script");
        if (opening && !kinds.ContainsKey(id))
        {
            return;
        }
        var source = ReadSource(path);
        var hash = ScriptFiles.Hash(source);
        var label = Path.GetFileNameWithoutExtension(path);
        var original = scripts.GetValueOrDefault(id) ?? new(id, shader ? "Shader" : "Code", label, source, []);
        if (!opening && !original.Missing && original.SourceHash is { } previous &&
            ScriptFiles.Hash(original.Source) != previous && hash != previous && source != original.Source)
        {
            throw new IOException(LanguageCatalog.Format("ScriptFileConflict", label));
        }
        scripts[id] = original with
        {
            Label = relative == original.Path ? original.Label : label,
            Path = relative, Source = !opening && !original.Missing && hash == original.SourceHash ? original.Source : source,
            SourceHash = hash, Missing = false
        };
        document = document with { ScriptFolderIds = document.ScriptFolderIds.SetItem(id, parent) };
    }

    private void ReadResource(string relative, string path, bool opening, bool reloadDocuments)
    {
        var resource = new ProjectResource(Guid.Empty, relative);
        var source = resource.IsText ? ReadSource(path) : "";
        var id = Identify(relative, "Resource", AssetDatabase.EmbeddedId(resource.Extension, source));
        if (opening && !kinds.ContainsKey(id))
        {
            return;
        }
        var revision = resource.IsText ? ScriptFiles.Hash(source) : AssetDisk.Stamp(path);
        ProjectResource[]? preserved = null;
        if (!opening && resource.IsText && resources.GetValueOrDefault(id) is { Missing: false, Revision: { } previous } old)
        {
            if (previous == revision)
            {
                source = old.Source;
                preserved = members[id].Select(child => child with { Path = $"{relative}/{child.Name}" }).ToArray();
            }
            else
            {
                var packed = SubAssetStorage.Pack(old, members[id]);
                if (ScriptFiles.Hash(packed) != previous && source != packed)
                {
                    throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", relative));
                }
            }
        }
        var profile = (opening || reloadDocuments || !resources.ContainsKey(id)) && metadata.TryGetValue(relative, out var settings)
            ? settings.ImportProfile : resources.GetValueOrDefault(id)?.ImportProfile;
        var parent = resource with { Id = id, Source = source, Revision = revision, ImportProfile = profile };
        ProjectResource[] group = preserved is null ? SubAssetStorage.Unpack(parent) : [parent, .. preserved];
        resources[id] = group[0];
        foreach (var child in group.Skip(1))
        {
            if (!scanned.Add(child.Id) || owners.ContainsKey(child.Id) || kinds.ContainsKey(child.Id) ||
                child.Id == AssetFolders.Root || !resources.TryAdd(child.Id, child))
            {
                throw AssetMetadata.Invalid(child.Path);
            }
        }
    }

    private string ReadSource(string path)
    {
        if (!sources.TryGetValue(path, out var text))
        {
            sources.Add(path, text = File.ReadAllText(path, ScriptFiles.utf8));
        }
        return text;
    }

    private AssetKind? MediaKind(string path, out string? icon)
    {
        icon = null;
        if (Path.GetExtension(path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase))
        {
            var data = Core.Assets.DataAssetDocument.Parse(ReadSource(path));
            icon = data?.Icon;
            return data?.TypeId == Core.Assets.EventScoreAsset.TYPE_ID ? AssetKind.Midi : null;
        }
        try
        {
            return AssetCatalog.Classify(path);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
