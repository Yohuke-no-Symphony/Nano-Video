using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

// Collect verifiable stable IDs during the scan. Write missing .meta files only after every file passes validation.
internal sealed class AssetScan
{
    private readonly ProjectFile file;
    private readonly Dictionary<string, AssetMetadata> known;
    private readonly Dictionary<Guid, string> kinds;
    private readonly Dictionary<string, Guid> folders = new(StringComparer.OrdinalIgnoreCase) { ["Assets"] = AssetFolders.Root };
    private readonly List<AssetFolder> directories = [];
    private readonly Dictionary<Guid, ProjectAsset> assets;
    private readonly Dictionary<Guid, ScriptAsset> scripts;
    private readonly Dictionary<Guid, ProjectResource> resources;
    private readonly Dictionary<Guid, TimelineDocument> timelines;
    private readonly Dictionary<Guid, GraphAsset> graphs;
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
        resources = document.Resources.ToDictionary(item => item.Id);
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
                var timeline = JsonFile.Read<TimelineDocument>(path);
                var id = Identify(relative, "Timeline", timeline.Id);
                if (!opening || kinds.ContainsKey(id))
                {
                    var current = !reloadDocuments ? timelines.GetValueOrDefault(id) ?? timeline : timeline;
                    timelines[id] = current with { Name = name, Path = relative };
                }
            }
            else if (extension == ".nvgraph")
            {
                var graph = JsonFile.Read<GraphAsset>(path);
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
            if (File.Exists(path))
            {
                scanned.Add(resource.Id);
                resources[resource.Id] = resource with { Source = resource.IsText ? ReadSource(path) : "", Missing = false };
            }
        }
        return Finish(opening, reloadDocuments);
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
            document = TimelineFiles.Index(file with { Document = document }).Document;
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
            var revision = extension is ".nvasset" or ".asmdef" or ".asmref" or ".axaml" or ".cs" or ".hlsl" or ".hlsli" or ".nvmat" or ".nvstyle" or ".nvrig" or ".nvpose" or ".nvanim"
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
        if (!opening && resource.IsText && resources.GetValueOrDefault(id) is { Missing: false, Revision: { } previous } old)
        {
            if (previous == revision)
            {
                source = old.Source;
            }
            else if (ScriptFiles.Hash(old.Source) != previous && source != old.Source)
            {
                throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", relative));
            }
        }
        var profile = (opening || reloadDocuments || !resources.ContainsKey(id)) && metadata.TryGetValue(relative, out var settings)
            ? settings.ImportProfile : resources.GetValueOrDefault(id)?.ImportProfile;
        resources[id] = resource with { Id = id, Source = source, Revision = revision, ImportProfile = profile };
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
