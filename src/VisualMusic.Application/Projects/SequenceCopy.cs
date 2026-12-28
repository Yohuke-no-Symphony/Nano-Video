using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

internal static class SequenceCopy
{
    internal static TimelineSequence Duplicate(TimelineSequence source,
        IReadOnlyDictionary<Guid, Guid>? assets = null, IReadOnlyDictionary<Guid, Guid>? graphs = null,
        Func<Guid, string, string>? portId = null)
    {
        var local = ProjectReferences.LocalSources(source).ToDictionary(id => id, _ => Guid.NewGuid());
        Guid Resolve(Guid id) => local.TryGetValue(id, out var copy) ? copy : assets?.GetValueOrDefault(id, id) ?? id;

        static AnimationCurve[] Curves(AnimationCurve[] curves) =>
            curves.Select(curve => curve with { Keys = [.. curve.Keys] }).ToArray();

        EffectInstance Effect(EffectInstance effect)
        {
            string Port(string key) => portId?.Invoke(effect.GraphId, key) ?? key;
            return effect with
            {
                Id = Guid.NewGuid(),
                GraphId = graphs?.GetValueOrDefault(effect.GraphId, effect.GraphId) ?? effect.GraphId,
                Parameters = effect.Parameters.ToDictionary(p => Port(p.Key), p => p.Value),
                Bindings = effect.Bindings.ToDictionary(p => Port(p.Key), p => Resolve(p.Value)),
                Curves = effect.Curves.Select(c => c with { Property = Port(c.Property), Keys = [.. c.Keys] }).ToArray()
            };
        }

        return source with
        {
            Markers = source.Markers.Select(marker => marker with { Id = local[marker.Id] }).ToArray(),
            Tracks = source.Tracks.Select(track => track with
            {
                Id = local[track.Id],
                ParentId = track.ParentId is { } parent ? local[parent] : null,
                Curves = Curves(track.Curves),
                Effects = track.Effects.Select(Effect).ToArray(),
                Clips = track.Clips.Select(clip => clip with
                {
                    Id = local[clip.Id], AssetId = clip.AssetId is { } id ? Resolve(id) : null,
                    Curves = Curves(clip.Curves),
                    Generator = clip.Generator is { } generator ? Effect(generator) : null,
                    Effects = clip.Effects.Select(Effect).ToArray()
                }).ToArray(),
                Transitions = track.Transitions.Select(t => t with
                {
                    Id = Guid.NewGuid(), LeftId = local[t.LeftId], RightId = local[t.RightId], Effect = Effect(t.Effect)
                }).ToArray()
            }).ToArray()
        };
    }
}
