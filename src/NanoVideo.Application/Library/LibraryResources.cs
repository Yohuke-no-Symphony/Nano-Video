using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Library;

internal static class LibraryResources
{
    internal static Dictionary<Guid, Guid> NewIds(ProjectDocument package) =>
        package.Assets.Select(a => a.Id).Concat(package.Resources.Select(r => r.Id))
            .ToDictionary(id => id, _ => Guid.NewGuid());

    internal static ProjectDocument SelectTimeline(ProjectFile file, string name)
    {
        var source = ScriptAssets.Normalize(file.Document);
        CompositionGraph.Validate(source);
        // Freeze variant content at its current state. No baseline in the template library should survive import.
        source = source with
        {
            Timelines = source.Timelines.Select(t => t with
            {
                Variant = null,
                Path = t.Path.Length == 0 ? TimelineFiles.RelativeName("Assets", t.Name, ".nvtimeline") : t.Path
            }).ToArray()
        };
        var selected = AssetPackage.Select(file with { Document = source }, [source.TimelineId])
            .Select(item => item.Id).ToHashSet();
        var graphs = source.Graphs.Where(graph => selected.Contains(graph.Id)).ToArray();
        var timelines = source.Timelines.Where(t => selected.Contains(t.Id)).ToArray();
        // Note-group assignments can reference scores that have no active clip or input binding.
        var schemes = graphs.SelectMany(item => item.Graph.Nodes).Select(node => node.GroupScheme).OfType<NoteGroupScheme>()
            .Concat(timelines.SelectMany(t => ProjectReferences.Effects(t.Sequence)
                .Concat(ProjectReferences.SuspendedGenerators(t.Sequence))).SelectMany(effect => effect.GroupOverrides.Values));
        selected.UnionWith(schemes.SelectMany(scheme => scheme.Assignments).Select(item => item.AssetId));
        return GroupFolders.Capture(source, new ProjectDocument(name, source.Width, source.Height, source.FrameRate)
        {
            TimelineId = source.TimelineId,
            TimelineName = source.TimelineName,
            Range = source.Range,
            Export = source.Export,
            Sequence = source.Sequence,
            Timelines = timelines,
            Graphs = graphs,
            Scripts = source.Scripts.Where(script => selected.Contains(script.Id)).ToArray(),
            Assets = source.Assets.Where(asset => selected.Contains(asset.Id)).ToArray(),
            Resources = source.Resources.Where(item => selected.Contains(item.Id)).ToArray(),
            Subclips = source.Subclips.Where(item => selected.Contains(item.Selection.AssetId)).ToArray()
        });
    }

    internal static ProjectDocument CopyMedia(ProjectDocument target, ProjectDocument package, string directory,
        IReadOnlyDictionary<Guid, Guid> ids)
    {
        var occupied = target.Assets.Select(asset => asset.Path.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copies = package.Assets.Select(asset =>
        {
            var copy = asset with { Id = ids[asset.Id] };
            var parent = AssetFolders.RelativePath(target, AssetFolders.FolderOf(target, copy));
            var path = AssetDisk.AvailablePath(directory, parent, Path.GetFileName(asset.Path),
                reserve: relative => occupied.Add(relative.Normalize()));
            return copy with { Path = path };
        });
        return target with { Assets = [.. target.Assets, .. copies] };
    }

    internal static ProjectDocument Collect(ProjectDocument source, ProjectDocument selection,
        bool explicitOnly = false, CancellationToken token = default)
    {
        var nodes = ProjectReferences.Nodes(selection).ToArray();
        var selectedScripts = ProjectReferences.Scripts(source, nodes, ProjectReferences.Sequences(selection), explicitOnly, token);
        var graphIds = selection.Graphs.Select(graph => graph.Id).ToHashSet();
        var queue = new Queue<Guid>(nodes.Select(n => n.AssetId).OfType<Guid>()
            .Concat(nodes.Select(n => n.MaterialId).OfType<Guid>())
            .Concat(selection.Graphs.SelectMany(ProjectReferences.LayerDependencies).Where(id => !graphIds.Contains(id)))
            .Concat(selectedScripts.Select(s => s.Id))
            .Concat(selectedScripts.Where(s => s.Kind != "Shader").SelectMany(s => ResourceReferences.DrawDependencies(source, s.Id)))
            .Concat(ProjectReferences.Sequences(selection).SelectMany(ProjectReferences.Media))
            .Concat(selection.Timelines.Select(t => t.Id).Append(selection.TimelineId)
                .SelectMany(id => ResourceReferences.Dependencies(selection, id))));
        var dependencies = new HashSet<Guid>();
        var parents = source.Resources.Where(item => item.SubAsset is not null)
            .ToDictionary(item => item.Id, item => item.SubAsset!.ParentId);
        while (queue.TryDequeue(out var id))
        {
            token.ThrowIfCancellationRequested();
            if (dependencies.Add(id))
            {
                if (parents.TryGetValue(id, out var parent))
                {
                    queue.Enqueue(parent);
                }
                foreach (var child in ResourceReferences.Dependencies(source, id))
                {
                    queue.Enqueue(child);
                }
            }
        }
        var assets = source.Assets.Where(asset => dependencies.Contains(asset.Id)).ToArray();
        var scripts = source.Scripts.Where(script => dependencies.Contains(script.Id)).ToArray();
        var resources = source.Resources.Where(item => dependencies.Contains(item.Id) && !item.Missing).ToArray();
        if (assets.Length + scripts.Length + resources.Length != dependencies.Count)
        {
            throw new InvalidDataException(LanguageCatalog.Get("LibraryMissingAsset"));
        }
        var subclips = source.Subclips.Where(item => dependencies.Contains(item.Selection.AssetId)).ToArray();
        return GroupFolders.Capture(source, selection with
        {
            Assets = assets, Scripts = scripts, Resources = resources, Subclips = subclips
        });
    }

    internal static ProjectDocument Copy(ProjectDocument target, ProjectDocument package, string directory,
        Dictionary<Guid, Guid> ids, Dictionary<Guid, Guid> scriptIds, Dictionary<Guid, Guid> graphIds)
    {
        target = ProjectSubclips.CopyForAssets(target, package, ids);
        if (package.Resources.Length == 0)
        {
            return target;
        }
        // Move source files containing #include and their headers under the same parent to preserve relative paths.
        var root = "Assets";
        var paths = package.Resources.Where(r => r.SubAsset is null).Select(r => r.Path).Concat(package.Scripts
            .Where(s => s.Kind == "Shader" && s.Path is not null).Select(s => s.Path!)).ToArray();
        var names = target.Resources.Select(r => r.Path).Concat(target.Scripts.Select(s => s.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Map(string path) => root + path["Assets".Length..];
        bool Exists(string relative)
        {
            var path = AssetDisk.Resolve(directory, relative);
            return names.Contains(relative) || Path.Exists(path) || Path.Exists(path + ".meta");
        }
        for (var suffix = 2; paths.Any(path => Exists(Map(path))); suffix++)
        {
            root = $"Assets/{package.Name} {suffix}";
        }

        Guid Id(Guid id) => scriptIds.GetValueOrDefault(id, graphIds.GetValueOrDefault(id, ids.GetValueOrDefault(id, id)));
        var resources = package.Resources.Select(item => item with
        {
            Id = Id(item.Id), Source = Remap(item, Id), Path = Map(item.Path), Revision = null,
            SubAsset = ProjectSelectionCopy.RemapMember(item, item.Path, Id)
        });
        var shaders = package.Scripts.Where(s => s.Kind == "Shader" && s.Path is not null)
            .ToDictionary(s => Id(s.Id), s => Map(s.Path!));
        return AssetFolders.IncludePaths(target with
        {
            Resources = [.. target.Resources, .. resources],
            Scripts = target.Scripts.Select(script => shaders.TryGetValue(script.Id, out var path)
                ? script with { Path = path } : script).ToArray()
        });
    }

    internal static string Remap(ProjectResource item, Func<Guid, Guid> id)
    {
        if (item.Extension == ".nvmat")
        {
            _ = JsonSerializer.Deserialize<MaterialAsset>(item.Source);
        }
        if (item.Extension == ".nvstyle")
        {
            _ = JsonSerializer.Deserialize<TextStyleAsset>(item.Source);
        }
        return ProjectSelectionCopy.RemapSource(item, id);
    }
}
