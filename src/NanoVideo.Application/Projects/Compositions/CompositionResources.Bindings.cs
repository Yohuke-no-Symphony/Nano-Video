using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static partial class CompositionResources
{
    private static IEnumerable<Guid> Links(TimelineSequence sequence) => sequence.Tracks.SelectMany(t => t.Clips)
        .SelectMany(clip => new[] { clip.AnimationLink, clip.StyleLink, clip.EffectsLink }).OfType<Guid>();

    private static IEnumerable<CompositionAddress> Addresses(TimelineSequence sequence) =>
        CompositionProperties.Published(sequence).Select(p => p.Address).Concat(
            sequence.Tracks.SelectMany(t => t.Clips).SelectMany(c => c.PropertyOverrides).Select(p => p.Address));

    private static void EnsureInstancePaths(ProjectDocument document, Clip instance)
    {
        if (document.Timelines.SelectMany(t => Addresses(t.Sequence)).Any(a => a.InstancePath.Contains(instance.Id)))
        {
            throw Binding(instance.Name);
        }
    }

    private static void EnsureIsolated(ProjectDocument document, TimelineSequence inner, TimelineSequence outer,
        HashSet<Guid> movedTracks, string name)
    {
        var inside = Ids(inner);
        var outside = Ids(outer);
        if (Links(inner).Intersect(Links(outer)).Any() ||
            DependsOn(document, inner, outside) || DependsOn(document, outer, [.. inside, .. movedTracks]))
        {
            throw Binding(name);
        }
        foreach (var timeline in document.Timelines)
        {
            var sequence = timeline.Sequence;
            if (Addresses(sequence).Any(address => inside.Contains(address.Target.ObjectId) || address.InstancePath.Any(inside.Contains)) ||
                sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.TextOverrides.Keys.Any(inside.Contains) ||
                    c.ImageOverrides.Keys.Any(inside.Contains)))
            {
                throw Binding(timeline.Name);
            }
        }
    }

    private static HashSet<Guid> Ids(TimelineSequence sequence) => ProjectReferences.LocalSources(sequence)
        .Concat(ProjectReferences.Effects(sequence).Select(e => e.Id)).ToHashSet();

    private static bool DependsOn(ProjectDocument document, TimelineSequence sequence, HashSet<Guid> targets)
    {
        var components = ProjectReferences.Components(sequence).ToArray();
        var drivers = ProjectReferences.Drivers(sequence).Concat(components.SelectMany(c => c.Music.Values));
        if (drivers.Any(d => d.Source is { } source && targets.Contains(source.ObjectId) ||
            d.ControllerId is { } controller && targets.Contains(controller)) ||
            sequence.Controllers.Any(c => c.TrackId is { } track && targets.Contains(track)) ||
            components.SelectMany(c => c.Objects.Values).Any(targets.Contains))
        {
            return true;
        }
        var graphs = document.Graphs.ToDictionary(graph => graph.Id);
        return ProjectReferences.Effects(sequence).Any(effect =>
            effect.BindingSources().Any(targets.Contains) ||
            graphs.TryGetValue(effect.GraphId, out var definition) &&
            definition.Graph.Nodes.SelectMany(node => SourceResolver.Resolve(effect, node)).Any(targets.Contains));
    }
}
