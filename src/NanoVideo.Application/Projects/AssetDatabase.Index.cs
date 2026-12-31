using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public static partial class AssetDatabase
{
    /// <summary>Opens a read-only project snapshot. The frozen directory provides logical IDs only. Load content exclusively from inputs registered in file.</summary>
    public static AssetReader Open(ProjectFile file, Func<string, AssetMediaInfo>? mediaProbe = null,
        CancellationToken token = default, AssetDirectory? directory = null)
    {
        token.ThrowIfCancellationRequested();
        file = file with { Document = CaptureCurrent(file.Document) };
        directory ??= file.Document.FrozenAssets ?? CreateDirectory(file, token);
        return new(directory, new AssetContentReader(file, directory, mediaProbe, token).Read);
    }

    /// <summary>Builds a snapshot of folders and references. Queries leave the project and its metadata untouched.</summary>
    public static AssetDirectory CreateDirectory(ProjectFile file, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var document = CaptureCurrent(file.Document);
        var items = DescribeAssets(document);
        var media = document.Assets.ToDictionary(item => item.Id);
        var owners = document.Resources.Where(r => r.SubAsset is not null).ToDictionary(r => r.Id, r => r.PhysicalPath);
        var files = document.TimelineFiles.Concat(document.GraphFiles)
            .Where(reference => reference.Revision is not null).Select(reference => reference.Id)
            .Concat(document.Scripts.Where(script => script.SourceHash is not null).Select(script => script.Id))
            .Concat(document.Resources.Where(resource => !resource.IsText || resource.Revision is not null)
                .Select(resource => resource.Id)).ToHashSet();
        var dependencies = new Dictionary<Guid, Guid[]>();
        var usages = new List<AssetUsage>();
        var missing = new HashSet<Guid>();
        var valid = new HashSet<Guid>();
        for (var index = 0; index < items.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var item = items[index];
            if (!valid.Add(item.Id) || item.Id == Guid.Empty)
            {
                throw AssetMetadata.Invalid(item.Path ?? item.Name);
            }
            if (item.Type == AssetType.Folder)
            {
                continue;
            }
            var path = item.Path is null ? null : AssetDisk.Resolve(file.DirectoryPath, owners.GetValueOrDefault(item.Id, item.Path));
            // New graphs and timelines have no disk baseline. Read their in-memory copies until the first save.
            if (item.Missing || path is not null && (media.ContainsKey(item.Id) || files.Contains(item.Id)) && !File.Exists(path))
            {
                missing.Add(item.Id);
                items[index] = item with { Missing = true };
            }
            if (media.TryGetValue(item.Id, out var source) && source.Icon is null && item.ParentAssetId is null)
            {
                continue;
            }
            var links = Usages(document, item.Id).Distinct().ToArray();
            if (links.Length > 0)
            {
                usages.AddRange(links);
                dependencies.Add(item.Id, links.Select(link => link.AssetId).Distinct().Order().ToArray());
            }
        }
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            if (dependencies.TryGetValue(item.Id, out var targets) &&
                targets.Any(target => missing.Contains(target) || !valid.Contains(target)))
            {
                items[index] = item with { MissingReference = true };
            }
        }
        return new(items, dependencies) { Usages = [.. usages], Subclips = [.. document.Subclips] };
    }

    private static ProjectDocument CaptureCurrent(ProjectDocument document) =>
        document.Timelines.Any(item => item.Id == document.TimelineId) ? TimelineFiles.Capture(document) : document;

    /// <summary>Reads logical filenames and categories without querying disk or dependencies. Supports unsaved documents and script dependency analysis.</summary>
    public static AssetInfo[] DescribeAssets(ProjectDocument document)
    {
        var result = new List<AssetInfo>();
        var paths = new Dictionary<Guid, string> { [AssetFolders.Root] = "Assets" };
        var folders = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["Assets"] = AssetFolders.Root };
        var children = document.Folders.ToLookup(item => item.ParentId);
        var pending = new Queue<Guid>();
        pending.Enqueue(AssetFolders.Root);
        result.Add(new(AssetFolders.Root, "Assets", AssetType.Folder, "Assets", AssetFolders.Root, "Assets"));
        while (pending.TryDequeue(out var parent))
        {
            foreach (var folder in children[parent])
            {
                var path = $"{paths[parent]}/{folder.Name}";
                if (!paths.TryAdd(folder.Id, path) || !folders.TryAdd(path.Normalize(), folder.Id))
                {
                    throw AssetMetadata.Invalid(path);
                }
                result.Add(new(folder.Id, folder.Name, AssetType.Folder, path, parent, paths[parent]));
                pending.Enqueue(folder.Id);
            }
        }
        if (paths.Count != document.Folders.Length + 1)
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetFolderInvalidParent"));
        }

        void Add(Guid id, string name, AssetType type, string? path, Guid? folderId = null,
            bool missing = false, GraphKind? graphKind = null)
        {
            if (string.IsNullOrEmpty(path))
            {
                path = null;
            }
            var split = path?.LastIndexOf('/') ?? -1;
            var folder = split > 0 ? path![..split] : "Assets";
            var parent = folderId ?? folders.GetValueOrDefault(folder.Normalize(), AssetFolders.Root);
            if (folderId.HasValue || split <= 0)
            {
                folder = paths.GetValueOrDefault(parent, "Assets");
            }
            result.Add(new(id, name, type, path, parent, folder, missing, graphKind));
        }

        foreach (var item in document.Assets)
        {
            var type = item.Kind switch
            {
                AssetKind.Audio => AssetType.Audio,
                AssetKind.Video => AssetType.Video,
                AssetKind.Midi => AssetType.Midi,
                AssetKind.Image => AssetType.Image,
                _ => throw AssetMetadata.Invalid(item.Name)
            };
            Add(item.Id, item.Name, type, item.Path, document.AssetFolderIds.TryGetValue(item.Id, out var folder)
                ? folder : null);
            var info = result[^1];
            result[^1] = info with
            {
                ParentAssetId = item.Origin?.ParentId, LocalKey = item.Origin?.Key, IsMainOutput = item.Origin?.Main == true,
                DataType = item.Kind == AssetKind.Midi && item.Path.EndsWith(".nvasset", StringComparison.OrdinalIgnoreCase)
                    ? EventScoreAsset.TYPE_ID : null
            };
        }
        foreach (var item in document.Timelines)
        {
            Add(item.Id, item.Id == document.TimelineId ? document.TimelineName : item.Name, AssetType.Timeline, item.Path);
        }
        foreach (var item in document.Graphs)
        {
            Add(item.Id, item.Name, AssetType.Graph, item.Path, graphKind: item.Kind);
        }
        foreach (var item in document.Scripts)
        {
            Add(item.Id, item.Label, item.Kind == "Shader" ? AssetType.Shader : AssetType.Script, item.Path,
                document.ScriptFolderIds.TryGetValue(item.Id, out var folder) ? folder : null, missing: item.Missing);
        }
        foreach (var item in document.Resources)
        {
            var dataType = RigDataType(item.Extension);
            var type = item.Extension switch
            {
                _ when dataType is not null => AssetType.DataAsset,
                ".nvmat" => AssetType.Material,
                ".nvstyle" => AssetType.TextStyle,
                ".hlsli" => AssetType.ShaderInclude,
                ".nvasset" => AssetType.DataAsset,
                _ when item.IsTextAsset => AssetType.TextAsset,
                _ when item.IsFont => AssetType.Font,
                _ => AssetType.Resource
            };
            Add(item.Id, item.Name, type, item.PhysicalPath, missing: item.Missing);
            result[^1] = result[^1] with
            {
                Path = item.Path,
                ParentAssetId = item.SubAsset?.ParentId ?? item.Origin?.ParentId,
                LocalKey = item.SubAsset is null ? item.Origin?.Key : item.Id.ToString("N"),
                IsMainOutput = item.Origin?.Main == true,
                DataType = item.Extension == ".nvasset" ? DataAssetDocument.Parse(item.Source)?.TypeId : dataType
            };
        }
        return [.. result.OrderBy(item => item.Path ?? $"{item.Folder}/{item.Name}",
            StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id)];
    }

    /// <summary>Editing dependencies include inactive media and recoverable overrides. Collect rendering dependencies separately per active node and instance.</summary>
    public static IEnumerable<Guid> Dependencies(ProjectDocument document, Guid id) =>
        Usages(document, id).Select(item => item.AssetId).Distinct();

    public static IEnumerable<AssetUsage> Usages(ProjectDocument document, Guid id)
    {
        if (document.Timelines.FirstOrDefault(item => item.Id == id) is { } timeline)
        {
            if (id == document.TimelineId)
            {
                timeline = timeline with { Sequence = document.Sequence };
            }
            var sequence = timeline.Sequence;
            var local = ProjectReferences.LocalSources(sequence)
                .Concat(ProjectReferences.Effects(sequence).Select(item => item.Id))
                .Concat(ProjectReferences.SuspendedGenerators(sequence).Select(item => item.Id))
                .Append(Guid.Empty).ToHashSet();
            foreach (var usage in TimelineUsages(timeline))
            {
                if (!local.Contains(usage.AssetId))
                {
                    yield return usage;
                }
            }
            yield break;
        }
        var seen = new HashSet<Guid> { Guid.Empty };
        var origin = document.Assets.FirstOrDefault(asset => asset.Id == id)?.Origin ??
            document.Resources.FirstOrDefault(asset => asset.Id == id)?.Origin;
        if (Guid.TryParse(document.Assets.FirstOrDefault(a => a.Id == id)?.Icon, out var icon) && seen.Add(icon))
        {
            yield return new(id, id, "icon", icon);
        }
        if (origin is not null)
        {
            seen.Add(origin.ParentId);
            yield return new(id, id, "import", origin.ParentId);
            foreach (var dependency in origin.Dependencies.Where(seen.Add))
            {
                yield return new(id, id, "import", dependency);
            }
        }
        if (document.Graphs.FirstOrDefault(item => item.Id == id) is { } graph)
        {
            foreach (var node in graph.Graph.Nodes)
            {
                if (node.AssetId is { } asset && asset != Guid.Empty)
                {
                    // Marker nodes use AssetId to refer to a marker in the timeline.
                    seen.Add(asset);
                    if (node.Kind is not ("Marker" or "OnMarker" or "VfxMarker"))
                    {
                        yield return new(id, node.Id, "asset", asset);
                    }
                }
                if (node.GraphId is { } child && child != Guid.Empty)
                {
                    seen.Add(child);
                    yield return new(id, node.Id, "graph", child);
                }
                if (node.ScriptId is { } script && script != Guid.Empty)
                {
                    seen.Add(script);
                    yield return new(id, node.Id, "script", script);
                }
                if (node.MaterialId is { } material && material != Guid.Empty)
                {
                    seen.Add(material);
                    yield return new(id, node.Id, "material", material);
                }
            }
        }
        foreach (var target in ResourceReferences.Dependencies(document, id)
            .Concat(ResourceReferences.DrawDependencies(document, id)))
        {
            if (seen.Add(target))
            {
                yield return new(id, id, "definition", target);
            }
        }
    }
}
