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
        while (queue.TryDequeue(out var id))
        {
            token.ThrowIfCancellationRequested();
            if (dependencies.Add(id))
            {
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
        Dictionary<Guid, Guid> ids, Dictionary<Guid, Guid> scriptIds)
    {
        target = ProjectSubclips.CopyForAssets(target, package, ids);
        if (package.Resources.Length == 0)
        {
            return target;
        }
        // 含 #include 的源码及头文件要一起改父目录，使所有相对引用原样有效。
        var root = "Assets";
        var paths = package.Resources.Select(r => r.Path).Concat(package.Scripts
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

        Guid Id(Guid id) => scriptIds.GetValueOrDefault(id, ids.GetValueOrDefault(id, id));
        var resources = package.Resources.Select(item => item with
        {
            Id = Id(item.Id), Source = Remap(item, Id), Path = Map(item.Path), Revision = null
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

    internal static string Remap(ProjectResource item, Func<Guid, Guid> Id)
    {
        if (item.Extension == ".nvmat" && JsonSerializer.Deserialize<MaterialAsset>(item.Source) is { } material)
        {
            return JsonSerializer.Serialize(material with
            {
                Id = Id(item.Id), ShaderId = Id(material.ShaderId),
                Passes = material.Passes.Select(pass => pass with { ShaderId = Id(pass.ShaderId) }).ToArray(),
                Textures = material.Textures.ToDictionary(pair => pair.Key, pair => Id(pair.Value))
            });
        }
        if (item.Extension == ".nvstyle" && JsonSerializer.Deserialize<TextStyleAsset>(item.Source) is { } style)
        {
            return JsonSerializer.Serialize(style with
            {
                Id = Id(item.Id), Style = style.Style with
                {
                    FontAssetId = style.Style.FontAssetId is { } font ? Id(font) : null
                }
            });
        }
        return item.Source;
    }
}
