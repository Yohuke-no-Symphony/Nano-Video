using NanoVideo.Localization;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

internal sealed class GroupInstantiation
{
    private readonly Dictionary<Guid, Guid> graphIds = [];
    private readonly Dictionary<Guid, Dictionary<Guid, Guid>> nodeIds = [];
    private readonly Dictionary<Guid, Guid> scriptIds = [];
    private readonly Dictionary<Guid, Guid> assetIds;
    private readonly ProjectDocument package;
    private readonly Dictionary<Guid, Guid> sourceIds = [];
    private readonly Dictionary<Guid, Guid> effectGraphs = [];
    private readonly Dictionary<Guid, Guid> links = [];
    private readonly bool preserveNodes;

    public GroupInstantiation(ProjectDocument package, Dictionary<Guid, Guid> assets,
        IReadOnlyDictionary<Guid, Guid>? packageIds = null)
    {
        this.package = package;
        assetIds = assets;
        preserveNodes = packageIds is not null;
        foreach (var script in package.Scripts)
        {
            // Child timelines and their components are copied before the graph definitions.
            scriptIds.Add(script.Id, packageIds?[script.Id] ?? Guid.NewGuid());
            sourceIds.Add(script.Id, scriptIds[script.Id]);
        }
        nodeIds[Guid.Empty] = (package.Graph?.Nodes ?? []).ToDictionary(node => node.Id, _ => Guid.NewGuid());
        foreach (var asset in package.Graphs)
        {
            graphIds.Add(asset.Id, packageIds?[asset.Id] ?? Guid.NewGuid());
            // An effect update must keep its published input keys stable, including those in nested graphs.
            nodeIds.Add(asset.Id, asset.Graph.Nodes.ToDictionary(node => node.Id,
                node => packageIds is null ? Guid.NewGuid() : node.Id));
        }
    }

    public ProjectDocument Insert(ProjectDocument target, string? directory, double? x, double? y)
    {
        var graph = target.Graph!;
        var source = package.Graph!;
        var dx = (x ?? graph.Nodes.Select(node => node.X).DefaultIfEmpty(-195).Max() + 225) - source.Nodes.Min(node => node.X);
        var dy = (y ?? graph.Nodes.Select(node => node.Y).DefaultIfEmpty(40).Min()) - source.Nodes.Min(node => node.Y);
        var result = Instantiate(target, directory, dx, dy);
        var added = result.Graph!;
        return result with
        {
            Graph = new([.. graph.Nodes, .. added.Nodes], [.. graph.Connections, .. added.Connections])
        };
    }

    internal ProjectDocument Instantiate(ProjectDocument target, string? directory, double dx = 0, double dy = 0,
        bool independent = false)
    {
        var scripts = new List<ScriptAsset>();
        var copied = new Dictionary<Guid, Guid>();
        var scope = $"Copy{Guid.NewGuid():N}";
        var rewritten = ScriptCopy.ForIsolation(package, assetIds.Concat(scriptIds).ToDictionary(), scope, default, independent);
        // A helper class may declare the GUID. Resolve the caller and helper in the same copy to avoid referencing original assets.
        var isolated = package.Scripts.Where(s => rewritten.ContainsKey(s.Id)).Select(ScriptCopy.Scope).ToHashSet();
        foreach (var script in package.Scripts)
        {
            var isolate = independent || isolated.Contains(ScriptCopy.Scope(script));
            if (!independent && script.Kind != "Shader" && ScriptAsset.IsFullSource(script.Source) &&
                !ScriptClassSource.IsGenerated(script.Source))
            {
                var same = target.Scripts.FirstOrDefault(s => !s.Missing && s.Kind == script.Kind && s.Source == script.Source);
                if (same is not null && !isolate)
                {
                    sourceIds[script.Id] = scriptIds[script.Id] = same.Id;
                    continue;
                }
                if (same is null && script.TypeName is { Length: > 0 } type && target.Scripts.Any(s => s.TypeName == type))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("LibraryClassConflict", type));
                }
            }
            var id = scriptIds[script.Id];
            copied.Add(script.Id, id);
            var original = rewritten.TryGetValue(script.Id, out var source) ? script with { Source = source } : script;
            if (isolate)
            {
                original = ScriptCopy.Isolate(original, scope);
            }
            scripts.Add(original with { Id = id, Path = null, SourceHash = null, Ports = [.. original.Ports] });
        }

        return ScriptAssets.Normalize(Merge(target, directory, scripts, copied, dx, dy));
    }

    private ProjectDocument Merge(ProjectDocument target, string? directory, IEnumerable<ScriptAsset> scripts,
        Dictionary<Guid, Guid> copied, double dx = 0, double dy = 0)
    {
        var definitions = CopyDefinitions(target, directory);
        var combined = target with
        {
            Scripts = [.. target.Scripts, .. scripts],
            Graphs = [.. target.Graphs, .. definitions],
            Graph = package.Graph is { } graph ? Clone(graph, Guid.Empty, dx, dy) : target.Graph
        };
        combined = GroupFolders.Merge(combined, package, copied, assetIds);
        if (directory is not null)
        {
            combined = LibraryResources.Copy(combined, package, directory, assetIds, scriptIds, graphIds);
        }
        return combined;
    }

    internal ProjectDocument ImportTimeline(ProjectFile target)
    {
        sourceIds.Add(package.TimelineId, target.Document.TimelineId);
        Register(package.Sequence);
        var children = package.Timelines.Where(t => t.Id != package.TimelineId).ToArray();
        var timeline = CopyChildren(target.Document, children, directory: target.DirectoryPath) with
        {
            Width = package.Width,
            Height = package.Height,
            FrameRate = package.FrameRate,
            Range = package.Range,
            Export = package.Export,
            Sequence = CopySequence(package.Sequence)
        };
        // Plan paths before rewriting script references. On a second import even a literal asset path must be private.
        var scripts = package.Scripts.Select(script => script with
        {
            Id = scriptIds[script.Id], Path = null, SourceHash = null, Ports = [.. script.Ports]
        });
        var combined = Merge(timeline, target.DirectoryPath, scripts, scriptIds);
        combined = LibraryResources.CopyMedia(combined, package, target.DirectoryPath, assetIds);
        if (package.Scripts.Length == 0)
        {
            return combined;
        }
        return IsolateScripts(combined, target.Path);
    }

    private ProjectDocument IsolateScripts(ProjectDocument combined, string projectPath)
    {
        var paths = ScriptFiles.PlannedPaths(combined, projectPath);
        var originals = scriptIds.ToDictionary(pair => pair.Value, pair => pair.Key);
        var planned = combined.Scripts.Select((item, index) =>
            originals.ContainsKey(item.Id) ? item with { Path = paths[index] } : item).ToArray();
        combined = combined with { Scripts = planned };
        var copies = assetIds.Concat(scriptIds).Concat(graphIds).ToDictionary();
        foreach (var item in package.Timelines)
        {
            copies.Add(item.Id, sourceIds[item.Id]);
        }
        var destinations = AssetDatabase.DescribeAssets(combined).ToDictionary(item => item.Id, item => item.Path);
        var importedPaths = AssetDatabase.DescribeAssets(package)
            .Where(item => item.Path is not null && copies.ContainsKey(item.Id))
            .ToDictionary(item => item.Path!, item => destinations[copies[item.Id]]!, StringComparer.OrdinalIgnoreCase);
        var scope = $"Copy{Guid.NewGuid():N}";
        var rewritten = ScriptCopy.ForIsolation(package, copies, scope, default, paths: importedPaths);
        for (var i = 0; i < planned.Length; i++)
        {
            var script = planned[i];
            if (!originals.TryGetValue(script.Id, out var original))
            {
                continue;
            }
            if (rewritten.TryGetValue(original, out var source))
            {
                script = script with { Source = source };
            }
            planned[i] = ScriptCopy.Isolate(script, scope);
        }
        return ScriptAssets.Normalize(combined);
    }

    internal void Register(TimelineSequence sequence, bool preserveIds = false)
    {
        SequenceCopy.Register(sequence, sourceIds, preserveIds);
        foreach (var effect in ProjectReferences.Effects(sequence).Concat(ProjectReferences.SuspendedGenerators(sequence)))
        {
            effectGraphs[effect.Id] = effect.GraphId;
        }
    }

    internal TimelineSequence CopySequence(TimelineSequence sequence, bool preserveIds = false)
    {
        foreach (var graph in ProjectReferences.Effects(sequence).Concat(ProjectReferences.SuspendedGenerators(sequence))
            .Where(e => e.GroupOverrides.Count > 0)
            .Select(e => e.GraphId).Distinct())
        {
            if (package.Graphs.FirstOrDefault(g => g.Id == graph) is not { } root)
            {
                continue;
            }
            foreach (var (owner, node, path, id) in GraphReferences.NoteGroups(root, package.Graphs))
            {
                if (path.Length == 0)
                {
                    continue;
                }
                var parent = root;
                Guid? instance = null;
                foreach (var step in path)
                {
                    var mapped = nodeIds[parent.Id][step];
                    instance = instance.HasValue ? GraphReferences.InstanceId(instance.Value, mapped) : mapped;
                    var next = parent.Graph.Nodes.Single(n => n.Id == step).GraphId;
                    parent = package.Graphs.Single(g => g.Id == next);
                }
                nodeIds[graph][id] = GraphReferences.InstanceId(instance!.Value, nodeIds[owner.Id][node.Id]);
            }
        }

        string Port(Guid graph, string key) => nodeIds.TryGetValue(graph, out var nodes) &&
            Guid.TryParseExact(key, "N", out var id) && nodes.TryGetValue(id, out var mapped)
                ? mapped.ToString("N") : key;
        return SequenceCopy.Duplicate(sequence, assetIds, graphIds, Port, sourceIds, links, preserveIds, effectGraphs);
    }

    internal ProjectDocument CopyChildren(ProjectDocument target, TimelineDocument[] children, string? reservedName = null,
        string? directory = null)
    {
        var names = target.Timelines.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (reservedName is not null)
        {
            names.Add(reservedName);
        }
        foreach (var child in children)
        {
            sourceIds.Add(child.Id, Guid.NewGuid());
            Register(child.Sequence);
        }
        var added = new List<TimelineDocument>();
        foreach (var child in children)
        {
            var folder = Path.GetDirectoryName(child.Path)?.Replace('\\', '/');
            var name = child.Name;
            string path;
            for (var suffix = 2; ; suffix++)
            {
                path = TimelineFiles.RelativeName(string.IsNullOrEmpty(folder) ? "Assets" : folder, name, ".nvtimeline");
                if (!names.Contains(name) && Available(directory, path))
                {
                    break;
                }
                name = $"{child.Name} {suffix}";
            }
            names.Add(name);
            added.Add(child with
            {
                Id = sourceIds[child.Id], Name = name, Path = path, Sequence = CopySequence(child.Sequence), Variant = null
            });
        }
        return target with { Timelines = [.. target.Timelines, .. added] };
    }

    private static bool Available(string? directory, string relative)
    {
        if (directory is null)
        {
            return true;
        }
        var path = AssetDisk.Resolve(directory, relative);
        return !Path.Exists(path) && !Path.Exists(path + ".meta");
    }

    private GraphAsset[] CopyDefinitions(ProjectDocument target, string? directory)
    {
        var names = target.Graphs.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = target.Graphs.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<GraphAsset> copies = [];
        foreach (var graph in package.Graphs)
        {
            var folder = Path.GetDirectoryName(graph.Path)?.Replace('\\', '/');
            var name = graph.Name;
            string path;
            for (var index = 2; ; index++)
            {
                path = TimelineFiles.RelativeName(string.IsNullOrEmpty(folder) ? "Assets" : folder, name, ".nvgraph");
                if (!names.Contains(name) && !paths.Contains(path) && Available(directory, path))
                {
                    break;
                }
                name = $"{graph.Name} {index}";
            }
            names.Add(name);
            paths.Add(path);
            copies.Add(graph with
            {
                Id = graphIds[graph.Id], Name = name, Graph = Clone(graph.Graph, graph.Id, 0, 0), Path = path,
                Definition = CloneDefinition(graph)
            });
        }
        return copies.ToArray();
    }

    internal LayerEffectDefinition? CloneDefinition(GraphAsset graph)
    {
        if (graph.Definition is not { } definition)
        {
            return null;
        }
        var owner = new Track(definition.OwnerId, graph.Name, TrackKind.Standard)
        {
            Components = definition.Components, Drivers = definition.Drivers, Effects = definition.Effects,
            Curves = definition.Curves
        };
        var portals = definition.Ports.ToDictionary(port => port.Id, port =>
            nodeIds[graph.Id].GetValueOrDefault(port.Id, port.Id));
        var local = new Dictionary<Guid, Guid>(scriptIds);
        foreach (var (id, mapped) in portals)
        {
            local[id] = mapped;
        }
        var timeline = new TimelineSequence { Tracks = [owner] };
        SequenceCopy.Register(timeline, local, preserveIds: true);
        string Port(Guid child, string key) => nodeIds.TryGetValue(child, out var ids) &&
            Guid.TryParseExact(key, "N", out var id) && ids.TryGetValue(id, out var mapped)
                ? mapped.ToString("N") : key;
        var copy = SequenceCopy.Duplicate(timeline, assetIds, graphIds, Port, local, preserveIds: true).Tracks[0];
        var children = definition.Effects.ToDictionary(effect => effect.Id, effect => effect.GraphId);
        return definition with
        {
            Components = copy.Components, Drivers = copy.Drivers, Effects = copy.Effects, Curves = copy.Curves,
            Ports = definition.Ports.Select(port => port with
            {
                Id = portals[port.Id],
                Target = children.TryGetValue(port.Target.ObjectId, out var child)
                    ? port.Target with { Property = Port(child, port.Target.Property) } : port.Target
            }).ToArray()
        };
    }

    internal NodeGraph Clone(NodeGraph source, Guid owner, double dx, double dy)
    {
        var ids = nodeIds[owner];
        var byId = source.Nodes.ToDictionary(node => node.Id);
        var groups = source.Nodes.Where(node => node.GroupId.HasValue).Select(node => node.GroupId!.Value)
            .Distinct().ToDictionary(id => id, id => preserveNodes ? id : Guid.NewGuid());

        // Public ports derive their IDs from interface nodes in the target graph. Remap parent wires and instance overrides with those nodes.
        string Port(VisualNode node, string key) => node.GraphId is { } child && Guid.TryParseExact(key, "N", out var id)
            && nodeIds[child].TryGetValue(id, out var mapped) ? mapped.ToString("N") : key;

        var nodes = source.Nodes.Select(node => (node with
        {
            Id = ids[node.Id], X = node.X + dx, Y = node.Y + dy,
            GroupId = node.GroupId is { } group ? groups[group] : null,
            GraphId = node.GraphId is { } child ? graphIds[child] : null,
            GroupScheme = node.GroupScheme?.RemapAssets(assetIds),
            AssetId = node.AssetId is { } asset ? sourceIds.GetValueOrDefault(asset, assetIds.GetValueOrDefault(asset, asset)) : null,
            MaterialId = node.MaterialId is { } material ? assetIds.GetValueOrDefault(material, material) : null,
            ScriptId = node.ScriptId is { } script ? scriptIds[script] : null,
            Settings = node.Settings.ToDictionary(pair => Port(node, pair.Key), pair => pair.Value),
            Ports = node.Ports.Select(port => port with { Id = Port(node, port.Id) }).ToArray()
        }).RemapBlackboardInput(ids)).ToArray();
        var edges = source.Connections.Select(edge => new Connection(
            ids[edge.From], Port(byId[edge.From], edge.Output), ids[edge.To], Port(byId[edge.To], edge.Input))).ToArray();
        return new(nodes, edges);
    }
}
