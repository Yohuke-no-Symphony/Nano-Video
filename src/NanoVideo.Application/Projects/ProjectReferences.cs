using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Queries dependencies across timelines and shared graphs, preferring unsaved edits for the active timeline.</summary>
public static partial class ProjectReferences
{
    public static IEnumerable<TimelineSequence> Sequences(ProjectDocument document) =>
        document.Timelines.Where(t => t.Id != document.TimelineId).Select(t => t.Sequence).Prepend(document.Sequence);

    public static IEnumerable<EffectInstance> Effects(TimelineSequence sequence)
    {
        foreach (var track in sequence.Tracks)
        {
            foreach (var effect in track.Effects)
            {
                yield return effect;
            }
            foreach (var transition in track.Transitions)
            {
                yield return transition.Effect;
            }
            foreach (var clip in track.Clips)
            {
                if (clip.Generator is { } generator)
                {
                    yield return generator;
                }
                foreach (var effect in clip.Effects)
                {
                    yield return effect;
                }
            }
        }
    }

    public static IEnumerable<ScriptComponent> Components(TimelineSequence sequence) =>
        sequence.Tracks.SelectMany(t => t.Components.Concat(t.Clips.SelectMany(c => c.Components)));

    public static IEnumerable<PropertyDriver> Drivers(TimelineSequence sequence) =>
        sequence.Tracks.SelectMany(track => track.Drivers.Values)
            .Concat(sequence.Tracks.SelectMany(track => track.Clips).SelectMany(clip => clip.Drivers.Values))
            .Concat(Effects(sequence).SelectMany(effect => effect.Drivers.Values))
            .SelectMany(group => group);

    internal static IEnumerable<Guid> LocalSources(TimelineSequence sequence) =>
        sequence.Tracks.Select(t => t.Id)
            .Concat(sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.Id))
            .Concat(sequence.Markers.Select(m => m.Id))
            .Concat(sequence.Blackboard.Variables.Select(v => v.Id))
            .Concat(sequence.Controllers.Select(c => c.Id))
            .Concat(Components(sequence).Select(component => component.Id));

    // Editing and copying protect recoverable resources. Rendering collects only active overrides.
    public static IEnumerable<Guid> Media(TimelineSequence sequence) => Media(sequence, true)
        .Concat(sequence.Blackboard.Variables.Where(v => v.Kind == BlackboardKind.Asset)
            .Select(v => v.DefaultValue.AssetId).OfType<Guid>())
        .Concat(sequence.Tracks.SelectMany(t => t.Clips).SelectMany(c => c.BlackboardInputs.Values)
            .Select(input => input.AssetId).OfType<Guid>())
        .Concat(Suspended(sequence).Select(item => item.Edit.AssetId).OfType<Guid>())
        .Concat(SuspendedGenerators(sequence).SelectMany(effect => effect.BindingSources()).Except(LocalSources(sequence)));

    internal static IEnumerable<SuspendedCompositionOverride> Suspended(TimelineSequence sequence) =>
        sequence.Tracks.SelectMany(t => t.Clips).SelectMany(clip => clip.SuspendedOverrides ?? []);

    internal static IEnumerable<EffectInstance> SuspendedGenerators(TimelineSequence sequence) =>
        sequence.Tracks.SelectMany(t => t.Clips).SelectMany(clip => clip.SuspendedGenerators ?? []);

    internal static IEnumerable<Guid> Media(TimelineSequence sequence, bool includePropertyOverrides)
    {
        var local = LocalSources(sequence).ToHashSet();
        return sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.AssetId).OfType<Guid>()
            .Concat(sequence.Controllers.Select(c => c.AssetId).OfType<Guid>())
            .Concat(sequence.Controllers.SelectMany(c => c.AssetBeats.Keys))
            .Concat(Components(sequence).SelectMany(c => c.Objects.Values).Where(id => !local.Contains(id)))
            .Concat(sequence.Tracks.SelectMany(t => t.Clips).SelectMany(c => c.ImageOverrides.Values))
            .Concat(includePropertyOverrides ? sequence.Tracks.SelectMany(t => t.Clips)
                .SelectMany(c => c.PropertyOverrides).Select(p => p.AssetId).OfType<Guid>() : [])
            .Concat(Effects(sequence).SelectMany(e => e.BindingSources()).Where(id => !local.Contains(id)));
    }

    internal static TimelineDocument[] Children(ProjectDocument document, TimelineSequence sequence)
    {
        var lookup = document.Timelines.ToDictionary(t => t.Id);
        HashSet<Guid> ids = [];
        Queue<TimelineSequence> queue = new();
        List<TimelineDocument> children = [];
        queue.Enqueue(sequence);
        while (queue.TryDequeue(out var current))
        {
            foreach (var clip in current.Tracks.SelectMany(t => t.Clips).Where(c => c.Kind == ClipKind.Composition))
            {
                if (clip.CompositionId is not { } id || !lookup.TryGetValue(id, out var timeline))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("CompositionNotFound", clip.Name));
                }
                if (ids.Add(id))
                {
                    children.Add(timeline);
                    queue.Enqueue(timeline.Sequence);
                }
            }
        }
        return [.. children];
    }

    internal static GraphAsset[] Definitions(ProjectDocument document, IEnumerable<TimelineSequence> sequences)
    {
        var ids = sequences.SelectMany(Effects).Select(e => e.GraphId).ToHashSet();
        var definitions = document.Graphs.Where(graph => graph.Definition != null).ToDictionary(graph => graph.Id);
        var pending = new Queue<Guid>(ids);
        while (pending.TryDequeue(out var current))
        {
            if (definitions.TryGetValue(current, out var definition))
            {
                foreach (var item in definition.Definition!.Effects.Where(effect => effect.UsesGraph))
                {
                    if (ids.Add(item.GraphId))
                    {
                        pending.Enqueue(item.GraphId);
                    }
                }
            }
        }
        var roots = document.Graphs.Where(g => ids.Contains(g.Id))
            .Select(g => new VisualNode(Guid.NewGuid(), "Subgraph", g.Name, 0, 0) { GraphId = g.Id });
        return GraphReferences.Resolve(new([.. roots], []), document.Graphs);
    }

    internal static ScriptAsset[] Scripts(ProjectDocument document, IEnumerable<VisualNode> nodes,
        IEnumerable<TimelineSequence> sequences, bool explicitOnly = false, CancellationToken token = default)
    {
        var ids = nodes.Select(node => node.ScriptId).OfType<Guid>().ToHashSet();
        ids.UnionWith(sequences.SelectMany(Components).Select(component => component.ScriptId));
        ids.UnionWith(Definitions(document, sequences).SelectMany(graph =>
            graph.Definition?.Components.Select(component => component.ScriptId) ?? []));
        var roots = document.Scripts.Where(script => ids.Contains(script.Id) && script.Kind != "Shader").ToArray();
        var assigned = Nodes(document).Select(n => n.ScriptId).OfType<Guid>().ToHashSet();
        assigned.UnionWith(Sequences(document).SelectMany(Components).Select(c => c.ScriptId));
        ids.UnionWith(ScriptBindings.Reachable(document.Scripts, roots, assigned, explicitOnly, token));
        return document.Scripts.Where(script => ids.Contains(script.Id)).ToArray();
    }

    public static IEnumerable<VisualNode> Nodes(ProjectDocument document) =>
        document.Graphs.SelectMany(g => g.Graph.Nodes).Concat(document.Graph?.Nodes ?? []);

    internal static IEnumerable<(EffectInstance? Instance, VisualNode Node)> Inputs(ProjectDocument document,
        bool includeUnassigned, Func<Guid, VisualNode[]>? compiledNodes)
    {
        var instances = Effects(document.Sequence).Where(e => e.UsesGraph && (includeUnassigned || e.Enabled)).ToLookup(e => e.GraphId);
        if (compiledNodes is not null)
        {
            foreach (var group in instances)
            {
                var nodes = compiledNodes(group.Key);
                foreach (var instance in group)
                {
                    foreach (var node in nodes)
                    {
                        yield return (instance, node);
                    }
                }
            }
            yield break;
        }

        var graphs = document.Graphs;
        if (!includeUnassigned)
        {
            var roots = graphs.Where(graph => instances.Contains(graph.Id))
                .Select(graph => new VisualNode(Guid.NewGuid(), "Subgraph", graph.Name, 0, 0) { GraphId = graph.Id });
            graphs = GraphReferences.Resolve(new([.. roots], []), graphs);
        }
        foreach (var graph in graphs)
        {
            foreach (var instance in instances[graph.Id].DefaultIfEmpty())
            {
                foreach (var node in graph.Graph.Nodes)
                {
                    // A root instance and a graph reference can share a file. Resolve parent wiring on expansion and retain the declared default asset while editing.
                    if (includeUnassigned || instance is not null || node.Kind != "GraphInput" || node.AssetId.HasValue)
                    {
                        yield return (instance, node);
                    }
                }
            }
        }
        foreach (var node in document.Graph?.Nodes ?? [])
        {
            yield return (null, node);
        }
    }

    /// <summary>Loads effective inputs only for evaluated instances. The editor still protects dependencies in all graph defaults.</summary>
    public static HashSet<Guid> PlaybackMedia(ProjectDocument document, Func<Guid, VisualNode[]> compiledNodes)
    {
        var clips = document.Sequence.Tracks.SelectMany(track => track.Clips).ToArray();
        var ids = clips.Select(clip => clip.AssetId).OfType<Guid>()
            .Concat(clips.SelectMany(clip => clip.ImageOverrides.Values)).ToHashSet();
        foreach (var id in clips.Where(c => !c.ContentDisabled && c.Kind == ClipKind.Rig)
            .Select(c => c.Rig?.RigId ?? throw RigBinding.Invalid(c.Name)).Distinct())
        {
            ids.UnionWith(RigResources.Get<RigAsset>(document, id).Images());
        }
        foreach (var (instance, node) in Inputs(document, false, compiledNodes))
        {
            if (SourceResolver.InputKind(node).HasValue)
            {
                ids.UnionWith(SourceResolver.Resolve(instance, node));
            }
        }
        ids.ExceptWith(LocalSources(document.Sequence));
        return ids;
    }

    internal static void ValidateGraphFiles(GraphAsset[] graphs)
    {
        if (graphs.Length == 0)
        {
            return;
        }
        var ids = graphs.Select(item => item.Id).ToHashSet();
        if (graphs.Any(item => item.Definition != null))
        {
            var known = graphs.ToDictionary(graph => graph.Id);
            foreach (var graph in graphs)
            {
                graph.Definition?.Validate(graph, known);
            }
        }
        var available = graphs.Select(item => item with
        {
            Graph = item.Graph with
            {
                Nodes = item.Graph.Nodes.Where(n => n.Kind == "Subgraph" && n.GraphId is { } id && ids.Contains(id)).ToArray()
            }
        }).ToArray();
        var references = available.SelectMany(item => item.Graph.Nodes);
        _ = GraphReferences.Resolve(new([.. references], []), available);
    }

    public static bool UsesAsset(ProjectDocument document, Guid id) =>
        document.Subclips.Any(item => item.Selection.AssetId == id) || ResourceReferences.IsReferenced(document, id) ||
        Sequences(document).Any(s => Media(s).Contains(id)) || Nodes(document).Any(n => n.AssetId == id);

    public static bool UsesGraph(ProjectDocument document, Guid id) =>
        Sequences(document).Any(s => Effects(s).Concat(SuspendedGenerators(s)).Any(e => e.GraphId == id)) ||
        Nodes(document).Any(n => n.GraphId == id) ||
        document.Resources.Any(item => item.Extension == ".nvmat" && ResourceReferences.Dependencies(document, item.Id).Contains(id)) ||
        document.Graphs.Any(graph => graph.Definition?.Effects.Any(item => item.GraphId == id) == true);
}
