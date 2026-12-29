using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

internal static class VersionScope
{
    internal static ProjectFile Capture(ProjectFile file,
        Func<MaterialAsset, MaterialInstance[], IEnumerable<Guid>>? activeTextures = null, CancellationToken token = default)
    {
        var document = TimelineFiles.Capture(TimelineFiles.Prepare(file).Document);
        var children = ProjectReferences.Children(document, document.Sequence);
        var timelines = document.Timelines.Where(t => t.Id == document.TimelineId || children.Any(child => child.Id == t.Id)).ToArray();
        var sequences = timelines.Select(timeline => timeline.Sequence).ToArray();
        var definitions = ProjectReferences.Definitions(document, sequences).Select(graph => graph.Id).ToHashSet();
        if (document.Graph is { } active)
        {
            definitions.UnionWith(GraphReferences.Resolve(active, document.Graphs).Select(graph => graph.Id));
        }
        var graphs = document.Graphs.Where(graph => definitions.Contains(graph.Id)).ToArray();
        var nodes = graphs.SelectMany(graph => graph.Graph.Nodes).Concat(document.Graph?.Nodes ?? []).ToArray();
        var draw = nodes.Any(n => n.Kind == "Draw" || n.Kind == "Code" && n.Ports.Any(p => p.IsOutput && p.Type == "Layer"))
            ? VersionDrawNodes.Reachable(graphs, sequences).ToArray() : [];
        var fromScripts = draw.Length > 0 ? VersionDrawResources.Collect(document, draw, token) : [];
        var instances = activeTextures is null ? null : sequences.SelectMany(ProjectReferences.Effects)
            .Select(effect => effect.Material).OfType<MaterialInstance>()
            .Concat(nodes.Select(node => node.MaterialId).OfType<Guid>().Select(id => new MaterialInstance(id)))
            .Concat(document.Resources.Where(r => r.Extension == ".nvmat" && fromScripts.Contains(r.Id))
                .Select(r => new MaterialInstance(r.Id)))
            .ToLookup(instance => instance.MaterialId);
        var local = sequences.SelectMany(ProjectReferences.LocalSources).ToHashSet();
        local.UnionWith(sequences.SelectMany(ProjectReferences.Effects).Select(effect => effect.Id));
        var required = new HashSet<Guid>();
        var pending = new Queue<Guid>();
        void Include(Guid? id)
        {
            if (id is { } value && value != Guid.Empty && !local.Contains(value) && required.Add(value))
            {
                pending.Enqueue(value);
            }
        }

        foreach (var timeline in timelines)
        {
            Include(timeline.MasterId);
            var resourcesUsed = ResourceReferences.TimelineResources(timeline.Sequence, activeTextures is null);
            foreach (var id in ProjectReferences.Media(timeline.Sequence).Concat(resourcesUsed))
            {
                Include(id);
            }
        }
        foreach (var node in nodes)
        {
            Include(node.AssetId);
            Include(node.MaterialId);
            Include(node.ScriptId);
        }
        foreach (var id in fromScripts)
        {
            Include(id);
        }
        // C# 工程共享一个编译单元，普通辅助类不一定出现在节点或组件引用表里。
        foreach (var script in document.Scripts.Where(script => script.Kind != "Shader"))
        {
            Include(script.Id);
        }
        var assets = document.Assets.Select(asset => asset.Id).ToHashSet();
        var resources = document.Resources.ToDictionary(resource => resource.Id);
        var scripts = document.Scripts.ToDictionary(script => script.Id);
        while (pending.TryDequeue(out var id))
        {
            if (assets.Contains(id))
            {
                continue;
            }
            if (scripts.TryGetValue(id, out var script))
            {
                if (script.Missing)
                {
                    throw Missing(script.Path ?? script.Label);
                }
                if (script.Kind == "Shader")
                {
                    _ = ShaderIncludes.Expand(document.Resources, script.Path ?? "", script.Source);
                }
            }
            else if (!resources.TryGetValue(id, out var resource) || resource.Missing)
            {
                throw Missing(resource?.Path ?? id.ToString());
            }
            else if (resource.Extension == ".nvmat")
            {
                // 普通引用检查需要保留禁用的 Pass。导出只依赖当前关键词实际启用的着色器。
                var material = JsonSerializer.Deserialize<MaterialAsset>(resource.Source) ?? throw Missing(resource.Path);
                // 仅渲染快照使用反射后的槽位。保存可编辑设计时仍保护所有原始引用。
                var textures = activeTextures is null ? material.Textures.Values :
                    activeTextures(material with { Id = id }, instances![id].ToArray());
                foreach (var dependency in material.ActiveShaders().Concat(textures))
                {
                    Include(dependency);
                }
                continue;
            }
            foreach (var dependency in ResourceReferences.Dependencies(document, id))
            {
                Include(dependency);
            }
        }
        var selected = AssetFolders.Prune(document with
        {
            Timelines = timelines,
            TimelineFiles = document.TimelineFiles.Where(item => timelines.Any(t => t.Id == item.Id)).ToArray(),
            Graphs = graphs,
            GraphFiles = document.GraphFiles.Where(item => definitions.Contains(item.Id)).ToArray(),
            Assets = document.Assets.Where(asset => required.Contains(asset.Id)).ToArray(),
            Subclips = document.Subclips.Where(clip => required.Contains(clip.Selection.AssetId)).ToArray(),
            Resources = document.Resources.Where(item => required.Contains(item.Id)).ToArray(),
            Scripts = document.Scripts.Where(script => required.Contains(script.Id)).ToArray()
        });
        CompositionGraph.Validate(selected);
        var snapshot = JsonSerializer.SerializeToElement(new VersionManifest(selected, selected.Graph, []))
            .Deserialize<VersionManifest>()!.Restore();
        return file with { Document = snapshot };
    }

    internal static InvalidDataException Missing(string path) =>
        new(LanguageCatalog.Format("VersionDependencyMissing", path));
}
