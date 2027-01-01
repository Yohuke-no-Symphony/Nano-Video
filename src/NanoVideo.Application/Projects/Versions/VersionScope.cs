using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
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
        CompositionGraph.Validate(document with { Timelines = timelines });
        var sequences = timelines.Select(timeline => timeline.Sequence).ToArray();
        // Projects store only built-in graph IDs. Queued jobs, history and export workers need the graph definitions captured at freeze time.
        var reachable = ProjectReferences.Definitions(document, sequences);
        var definitions = reachable.Select(graph => graph.Id).ToHashSet();
        var presets = sequences.SelectMany(ProjectReferences.Effects)
            .Concat(reachable.SelectMany(graph => graph.Definition?.Effects ?? []))
            .Where(e => e.UsesGraph && !e.MissingDependency)
            .Select(e => e.GraphId).Except(document.Graphs.Select(g => g.Id)).ToHashSet();
        if (presets.Count > 0)
        {
            var pinned = GraphPresets.All.Where(g => presets.Contains(g.Id)).ToArray();
            definitions.UnionWith(pinned.Select(graph => graph.Id));
            document = document with { Graphs = [.. document.Graphs, .. pinned] };
        }
        if (document.Graph is { } active)
        {
            definitions.UnionWith(GraphReferences.Resolve(active, document.Graphs).Select(graph => graph.Id));
        }
        var graphs = document.Graphs.Where(graph => definitions.Contains(graph.Id)).ToArray();
        var nodes = graphs.SelectMany(graph => graph.Graph.Nodes).Concat(document.Graph?.Nodes ?? []).ToArray();
        var hasDatabase = ResourceReferences.UsesAssetDirectory(document);
        var roots = nodes.Any(n => n.Kind is "Draw" or "Code")
            ? VersionDrawNodes.Reachable(graphs, sequences, hasDatabase).ToArray() : [];
        if (hasDatabase && document.Graph is { } activeGraph)
        {
            roots = [.. roots, .. activeGraph.Nodes.Where(node => node.Kind is "Code" or "Draw")];
        }
        var components = sequences.SelectMany(ProjectReferences.Components)
            .Concat(graphs.SelectMany(graph => graph.Definition?.Components ?? []))
            .Where(component => component.Enabled).Select(component => component.ScriptId).ToHashSet();
        // Resolve ownership before analyzing calls so editor helpers cannot add data to a render snapshot.
        var assemblyInputs = document.Resources.Where(ScriptAssemblyPlan.IsInput).ToArray();
        var groups = ScriptAssemblyPlan.Create(document.Scripts, assemblyInputs, runtimeOnly: true);
        var runtimeScripts = groups.SelectMany(group => group.Scripts).Select(script => script.Id).ToHashSet();
        var runtimeInputs = groups.SelectMany(group => group.DefinitionIds.Concat(group.Libraries.Select(r => r.Id))).ToHashSet();
        if (runtimeScripts.Count > 0)
        {
            runtimeInputs.UnionWith(ScriptAssemblyPlan.NativeLibraries(assemblyInputs, true).Select(r => r.Id));
        }
        var excluded = assemblyInputs.Where(r => !runtimeInputs.Contains(r.Id)).Select(r => r.Id).ToHashSet();
        var usage = roots.Length > 0 || components.Count > 0
            ? VersionDrawResources.Collect(document, roots, components, token, runtimeScripts) : new ScriptAssetUsage();
        var fromScripts = usage.Resolve(document, strict: true).ToHashSet();
        fromScripts.UnionWith(DataReferences.Enumerate(document.Settings));
        if (usage.UsesDirectory || document.Settings.Pages.Count > 0)
        {
            var directory = file.Document.FrozenAssets ?? AssetDatabase.CreateDirectory(file with { Document = document }, token);
            document = document with { FrozenAssets = directory };
            definitions.UnionWith(document.Graphs.Where(graph => fromScripts.Contains(graph.Id)).Select(graph => graph.Id));
            timelines = timelines.Concat(document.Timelines.Where(t => fromScripts.Contains(t.Id))).DistinctBy(t => t.Id).ToArray();
        }
        var (materials, mediaOverrides) = activeTextures is null ? ([], []) : RenderInstances(document, timelines, token);
        var instances = activeTextures is null ? null : materials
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
            if (id is { } value && value != Guid.Empty && !local.Contains(value) && !excluded.Contains(value) && required.Add(value))
            {
                pending.Enqueue(value);
            }
        }

        foreach (var timeline in timelines)
        {
            var resourcesUsed = ResourceReferences.TimelineResources(timeline.Sequence, activeTextures is null);
            foreach (var id in ProjectReferences.Media(timeline.Sequence, activeTextures is null).Concat(resourcesUsed))
            {
                Include(id);
            }
        }
        foreach (var id in mediaOverrides)
        {
            Include(id);
        }
        foreach (var id in graphs.SelectMany(ProjectReferences.LayerDependencies).Where(id => !definitions.Contains(id)))
        {
            Include(id);
        }
        foreach (var node in nodes)
        {
            if (node.Kind is not ("Marker" or "OnMarker" or "VfxMarker"))
            {
                Include(node.AssetId);
            }
            Include(node.MaterialId);
            Include(node.ScriptId);
        }
        foreach (var id in fromScripts)
        {
            Include(id);
        }
        // Unreferenced helpers may still be called by a script. Keep the exact assembly inputs for these sources.
        foreach (var id in runtimeScripts.Concat(runtimeInputs))
        {
            Include(id);
        }
        var assets = document.Assets.Select(asset => asset.Id).ToHashSet();
        var mainOutputs = document.Assets.Where(item => item.Origin?.Main == true)
            .ToLookup(item => item.Origin!.ParentId);
        var resources = document.Resources.ToDictionary(resource => resource.Id);
        var scripts = document.Scripts.ToDictionary(script => script.Id);
        var shaderGraphs = document.Graphs.Where(graph => graph.Kind == GraphKind.Shader).ToDictionary(graph => graph.Id);
        while (pending.TryDequeue(out var id))
        {
            foreach (var output in mainOutputs[id])
            {
                Include(output.Id);
            }
            if (assets.Contains(id) || definitions.Contains(id) || timelines.Any(t => t.Id == id))
            {
                continue;
            }
            if (shaderGraphs.TryGetValue(id, out var shaderGraph))
            {
                // A .nvmat can use a shader graph as its main shader. Keep graph and function dependencies so the worker can rebuild GPU resources.
                var dependencies = GraphReferences.Resolve(shaderGraph.Graph, document.Graphs, shaderGraph);
                foreach (var definition in dependencies.Prepend(shaderGraph).Where(graph => definitions.Add(graph.Id)))
                {
                    foreach (var node in definition.Graph.Nodes)
                    {
                        Include(node.ScriptId);
                        Include(node.MaterialId);
                        if (activeTextures is null || node.Ports is not [{ Type: "Texture2D" }])
                        {
                            Include(node.AssetId);
                        }
                    }
                }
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
            else if (!resources.ContainsKey(id) && DefaultFonts.Resources.FirstOrDefault(font => font.Id == id) is { } font)
            {
                // Capture an unsaved design without writing to the working Assets directory.
                var bundled = ProjectWritePlan.LocateFont(file with { Document = document }, font);
                resources.Add(id, bundled);
                document = document with { Resources = [.. document.Resources, bundled] };
                continue;
            }
            else if (!resources.TryGetValue(id, out var resource) || resource.Missing)
            {
                throw Missing(resource?.Path ?? id.ToString());
            }
            else if (activeTextures is not null && RigResources.IsAnimator(resource))
            {
                // The target rig is already selected by its clip. Keep every state action, including later transitions.
                var animator = RigResources.Read<RigAnimator>(resource);
                foreach (var idToInclude in RigResources.Motions(animator).Concat(animator.Layers.Select(l => l.MaskId).OfType<Guid>()))
                {
                    Include(idToInclude);
                }
                continue;
            }
            else if (activeTextures is not null && (resource.Extension == ".nvpose" || RigResources.IsAnimation(resource) || RigResources.IsMask(resource)))
            {
                // Playback maps the stored channels onto the clip's own rig, already included by TimelineResources.
                // Only editable snapshots need the source rig and its artwork for future remapping.
                continue;
            }
            else if (resource.Extension == ".nvmat")
            {
                // General reference checks include disabled passes. Export depends only on shaders enabled by the current keywords.
                var material = JsonSerializer.Deserialize<MaterialAsset>(resource.Source) ?? throw Missing(resource.Path);
                // Only render snapshots use reflected slots. Preserve all original references when saving an editable design.
                var textures = activeTextures is null ? material.Textures.Values :
                    activeTextures(material with { Id = id }, instances![id].ToArray());
                foreach (var dependency in material.ActiveShaders().Concat(textures))
                {
                    Include(dependency);
                }
                continue;
            }
            if (scripts.TryGetValue(id, out var runtime) && runtime.Kind != "Shader")
            {
                // Editor templates on runtime classes belong to the editable project, never to a render snapshot.
                if (!runtimeScripts.Contains(runtime.Id))
                {
                    throw Missing(runtime.Path!);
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
            Graphs = document.Graphs.Where(graph => definitions.Contains(graph.Id)).ToArray(),
            GraphFiles = document.GraphFiles.Where(item => definitions.Contains(item.Id)).ToArray(),
            Assets = document.Assets.Where(asset => required.Contains(asset.Id)).ToArray(),
            Subclips = document.Subclips.Where(clip => required.Contains(clip.Selection.AssetId)).ToArray(),
            Resources = document.Resources.Where(item => required.Contains(item.Id)).ToArray(),
            Scripts = document.Scripts.Where(script => required.Contains(script.Id)).ToArray()
        });
        var snapshot = JsonSerializer.SerializeToElement(new VersionManifest(selected, selected.Graph, []))
            .Deserialize<VersionManifest>()!.Restore();
        return file with { Document = snapshot };
    }

    // Editable versions preserve old bindings. During rendering, apply texture overrides along each instance path to exclude superseded images.
    private static (List<MaterialInstance> Materials, HashSet<Guid> Media) RenderInstances(
        ProjectDocument document, TimelineDocument[] timelines, CancellationToken token)
    {
        var sources = timelines.ToDictionary(timeline => timeline.Id, timeline => timeline.Sequence);
        var defaults = new HashSet<Guid>();
        var materials = new List<MaterialInstance>();
        var media = new HashSet<Guid>();
        var pending = new Queue<TimelineSequence>();
        pending.Enqueue(BlackboardResolver.Apply(document).Sequence);
        while (pending.TryDequeue(out var sequence))
        {
            token.ThrowIfCancellationRequested();
            materials.AddRange(ProjectReferences.LayerMaterials(document, sequence));
            foreach (var clip in sequence.Tracks.SelectMany(track => track.Clips).Where(c => c.Kind == ClipKind.Composition))
            {
                var id = clip.CompositionId!.Value;
                var child = sources[id];
                if (child.Blackboard.Variables.Length != 0)
                {
                    child = BlackboardResolver.Apply(document with { Sequence = child }, clip.BlackboardInputs).Sequence;
                }
                var edits = clip.PropertyOverrides.Where(edit => edit.AssetId.HasValue).ToArray();
                if (edits.Length > 0)
                {
                    var targets = ProjectReferences.Effects(child).Where(e => e.Material is not null).Select(e => e.Id).ToHashSet();
                    // Keep graph and media references intact. Only material slots need a pass check after applying instance overrides.
                    foreach (var edit in edits.Where(edit => edit.Address.InstancePath.Length == 0 &&
                        !targets.Contains(edit.Address.Target.ObjectId)))
                    {
                        media.Add(edit.AssetId!.Value);
                    }
                    edits = edits.Where(edit => edit.Address.InstancePath.Length > 0 ||
                        targets.Contains(edit.Address.Target.ObjectId)).ToArray();
                }
                if (edits.Length > 0)
                {
                    pending.Enqueue(CompositionProperties.Resolve(document with { Sequence = child }, edits).Sequence);
                }
                else if (clip.BlackboardInputs.Count > 0 || defaults.Add(id))
                {
                    pending.Enqueue(child);
                }
            }
        }
        return (materials, media);
    }

    internal static InvalidDataException Missing(string path) =>
        new(LanguageCatalog.Format("VersionDependencyMissing", path));
}
