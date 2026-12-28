using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>查询全部时间线与共享图的依赖，活动时间线优先读取尚未保存的编辑状态。</summary>
public static class ProjectReferences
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

    internal static IEnumerable<Guid> LocalSources(TimelineSequence sequence) =>
        sequence.Tracks.Select(t => t.Id)
            .Concat(sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.Id))
            .Concat(sequence.Markers.Select(m => m.Id));

    public static IEnumerable<Guid> Media(TimelineSequence sequence)
    {
        var local = LocalSources(sequence).ToHashSet();
        return sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.AssetId).OfType<Guid>()
            .Concat(sequence.Tracks.SelectMany(t => t.Clips).SelectMany(c => c.ImageOverrides.Values))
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
        var roots = document.Graphs.Where(g => ids.Contains(g.Id))
            .Select(g => new VisualNode(Guid.NewGuid(), "Subgraph", g.Name, 0, 0) { GraphId = g.Id });
        return GraphReferences.Resolve(new([.. roots], []), document.Graphs);
    }

    internal static ScriptAsset[] Scripts(ProjectDocument document, IEnumerable<VisualNode> nodes)
    {
        var ids = nodes.Select(node => node.ScriptId).OfType<Guid>().ToHashSet();
        var scopes = document.Scripts.Where(script => ids.Contains(script.Id) && script.Kind != "Shader")
            .Select(ScriptCopy.Scope).ToHashSet();
        var assigned = Nodes(document).Select(n => n.ScriptId).OfType<Guid>().ToHashSet();
        return document.Scripts.Where(script => ids.Contains(script.Id) ||
            !assigned.Contains(script.Id) && !script.IsNode && script.Kind != "Shader" &&
            !ScriptClassSource.IsGenerated(script.Source) && scopes.Contains(ScriptCopy.Scope(script))).ToArray();
    }

    public static IEnumerable<VisualNode> Nodes(ProjectDocument document) =>
        document.Graphs.SelectMany(g => g.Graph.Nodes).Concat(document.Graph?.Nodes ?? []);

    internal static IEnumerable<VisualNode> ActiveNodes(ProjectDocument document)
    {
        var used = Effects(document.Sequence).Where(effect => effect.Enabled).Select(effect => effect.GraphId).ToHashSet();
        var roots = document.Graphs.Where(graph => used.Contains(graph.Id))
            .Select(graph => new VisualNode(Guid.NewGuid(), "Subgraph", graph.Name, 0, 0) { GraphId = graph.Id });
        var definitions = GraphReferences.Resolve(new([.. roots], []), document.Graphs);
        return definitions.SelectMany(graph => graph.Graph.Nodes).Concat(document.Graph?.Nodes ?? []);
    }

    internal static void ValidateGraphFiles(GraphAsset[] graphs)
    {
        if (graphs.Length == 0)
        {
            return;
        }
        var ids = graphs.Select(item => item.Id).ToHashSet();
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
        document.MasterId == id || document.Timelines.Any(t => t.Id != document.TimelineId && t.MasterId == id) ||
        Sequences(document).Any(s => Media(s).Contains(id)) || Nodes(document).Any(n => n.AssetId == id);

    public static bool UsesGraph(ProjectDocument document, Guid id) =>
        Sequences(document).Any(s => Effects(s).Any(e => e.GraphId == id)) || Nodes(document).Any(n => n.GraphId == id);
}
