using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class VariantProjection
{
    internal static Dictionary<Guid, Guid> Register(TimelineDocument source, Dictionary<Guid, Guid>? existing = null)
    {
        var sequence = source.Sequence;
        var clips = sequence.Tracks.SelectMany(t => t.Clips).ToArray();
        var ids = existing is null ? [] : new Dictionary<Guid, Guid>(existing);
        var members = ProjectReferences.LocalSources(sequence)
            .Concat(ProjectReferences.Effects(sequence).Select(e => e.Id))
            .Concat(ProjectReferences.Drivers(sequence).Select(d => d.Id))
            .Concat(ProjectReferences.Components(sequence).SelectMany(c => c.Music.Values).Select(d => d.Id))
            .Concat(sequence.Tracks.SelectMany(t => t.Transitions).Select(t => t.Id))
            .Concat(sequence.Parameters.Select(p => p.Id))
            .Concat(clips.SelectMany(c => c.PropertyOverrides).Select(p => p.Id))
            .Concat(clips.SelectMany(c => c.PropertyOverrides).SelectMany(p => p.LocalDrivers).Select(d => d.Id))
            .Concat(clips.SelectMany(c => new[] { c.AnimationLink, c.StyleLink, c.EffectsLink }).OfType<Guid>());
        foreach (var id in members)
        {
            ids.TryAdd(id, Guid.NewGuid());
        }
        return ids;
    }

    internal static TimelineDocument Project(TimelineDocument source, TimelineDocument target, Dictionary<Guid, Guid> ids)
    {
        var sequence = SequenceCopy.Duplicate(source.Sequence, sources: ids, links: ids, preserveIds: true);
        // SequenceCopy preserves identities of drivers, transitions and public declarations when requested.
        // Give those records the same mapped ID in both the baseline and the next source projection.
        var tree = JsonSerializer.SerializeToNode(sequence)!;
        Remap(tree, ids);
        return source with
        {
            Id = target.Id, Name = target.Name, Path = target.Path, Variant = null,
            Sequence = tree.Deserialize<TimelineSequence>()!
        };
    }

    private static void Remap(JsonNode? node, Dictionary<Guid, Guid> ids)
    {
        if (node is JsonObject item)
        {
            if (item["Id"] is JsonValue value && value.TryGetValue<Guid>(out var key) && ids.TryGetValue(key, out var mapped))
            {
                item["Id"] = mapped;
            }
            foreach (var pair in item)
            {
                Remap(pair.Value, ids);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var child in array)
            {
                Remap(child, ids);
            }
        }
    }
}
