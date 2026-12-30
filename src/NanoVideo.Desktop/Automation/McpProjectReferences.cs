using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Automation;

internal static class McpProjectReferences
{
    internal static IEnumerable<McpReference> Find(ProjectDocument document, Guid target, CancellationToken token)
    {
        var definitions = document.Graphs.Select(g => g.Id).Concat(document.Resources.Select(r => r.Id))
            .Concat(document.Scripts.Select(s => s.Id)).ToArray();
        if (!definitions.Contains(target) && !document.Assets.Any(a => a.Id == target) && !GraphPresets.All.Any(g => g.Id == target) &&
            !document.Timelines.Any(t => t.Id == target || ProjectReferences.Effects(t.Sequence).Any(e => e.Id == target) ||
                t.Sequence.Tracks.SelectMany(track => track.Clips).Any(c => c.SuspendedGenerators?.Any(e => e.Id == target) == true) ||
                ProjectReferences.Components(t.Sequence).Any(component => component.Id == target)))
        {
            throw new McpFailure("invalid_reference", "The target does not exist in this project.", new { target });
        }
        var edges = definitions.SelectMany(owner => AssetDatabase.Dependencies(document, owner)
            .Distinct().Select(dependency => (owner, dependency))).ToLookup(edge => edge.dependency);
        var affected = new HashSet<Guid> { target };
        var queue = new Queue<Guid>();
        queue.Enqueue(target);
        while (queue.TryDequeue(out var dependency))
        {
            token.ThrowIfCancellationRequested();
            foreach (var edge in edges[dependency])
            {
                if (affected.Add(edge.owner))
                {
                    queue.Enqueue(edge.owner);
                }
                yield return new(edge.owner, "definition", dependency, DefinitionId: edge.owner);
            }
        }

        var parents = document.Timelines.SelectMany(t => t.Sequence.Tracks.SelectMany(track => track.Clips)
            .Where(c => c.CompositionId.HasValue).Select(c => (parent: t.Id, instance: c.Id, child: c.CompositionId!.Value)))
            .ToLookup(edge => edge.child);
        foreach (var timeline in document.Timelines)
        {
            foreach (var usage in Uses(timeline))
            {
                if (!affected.Contains(usage.SourceId))
                {
                    continue;
                }
                var instances = new Stack<McpReference>();
                instances.Push(usage);
                while (instances.TryPop(out var current))
                {
                    token.ThrowIfCancellationRequested();
                    yield return current;
                    foreach (var parent in parents[current.TimelineId!.Value])
                    {
                        if (!current.InstancePath.Contains(parent.instance))
                        {
                            instances.Push(current with
                            {
                                TimelineId = parent.parent, InstancePath = [parent.instance, .. current.InstancePath]
                            });
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<McpReference> Uses(TimelineDocument timeline) =>
        AssetDatabase.TimelineUsages(timeline).Select(usage => new McpReference(
            usage.ObjectId, usage.Property, usage.AssetId, timeline.Id, usage.TrackId, usage.ClipId)
        {
            Suspended = usage.Suspended, OverrideId = usage.OverrideId
        });
}
