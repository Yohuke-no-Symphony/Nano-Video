using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

/// <summary>在时间线快照内更新既有绑定，切分后的单段仍可被独立选择。</summary>
public static class ClipBindings
{
    /// <summary>仅扩展切分时已引用原片段的输入。</summary>
    public static TimelineSequence Split(TimelineSequence sequence, Guid original, Guid additional)
    {
        if (original == Guid.Empty || additional == Guid.Empty || original == additional)
        {
            throw new ArgumentException(LanguageCatalog.Get("ClipSplitRequiresUniqueIds"));
        }
        return Rewrite(sequence, id => id == original, ids => ids.Contains(additional) ? ids : [.. ids, additional]);
    }

    /// <summary>移除已被覆盖或删除的片段，保留同一输入的其他段。</summary>
    public static TimelineSequence Remove(TimelineSequence sequence, IEnumerable<Guid> removed)
    {
        var ids = removed.ToHashSet();
        return ids.Count == 0 ? sequence : Rewrite(sequence, ids.Contains,
            sources => sources.Where(id => !ids.Contains(id)).ToArray());
    }

    /// <summary>复制片段时重映射副本内部的来源，保留外部引用。</summary>
    public static EffectInstance Remap(EffectInstance effect, IReadOnlyDictionary<Guid, Guid> ids)
    {
        Guid Resolve(Guid id) => ids.GetValueOrDefault(id, id);
        return effect with
        {
            Bindings = effect.Bindings.ToDictionary(pair => pair.Key, pair => Resolve(pair.Value)),
            AdditionalBindings = effect.AdditionalBindings.ToDictionary(pair => pair.Key,
                pair => pair.Value.Select(Resolve).ToArray())
        };
    }

    private static TimelineSequence Rewrite(TimelineSequence sequence, Func<Guid, bool> affected,
        Func<Guid[], Guid[]> replace)
    {
        EffectInstance Edit(EffectInstance effect)
        {
            if (!effect.BindingSources().Any(affected))
            {
                return effect;
            }
            var bindings = new Dictionary<string, Guid>(effect.Bindings);
            var additional = new Dictionary<string, Guid[]>(effect.AdditionalBindings);
            foreach (var key in effect.Bindings.Keys)
            {
                var sources = effect.Sources(key);
                if (!sources.Any(affected))
                {
                    continue;
                }
                var mapped = replace(sources);
                bindings[key] = mapped.FirstOrDefault();
                if (mapped.Length > 1)
                {
                    additional[key] = mapped[1..];
                }
                else
                {
                    additional.Remove(key);
                }
            }
            return effect with { Bindings = bindings, AdditionalBindings = additional };
        }

        return MapOwners(sequence, Edit, clip =>
        {
            var saved = clip.SuspendedGenerators is { } generators ? Map(generators, Edit) : null;
            return saved == clip.SuspendedGenerators ? clip : clip with { SuspendedGenerators = saved };
        });
    }

    /// <summary>依次更新效果、片段和轨道的绑定，保留未改动的对象及其数组。</summary>
    public static TimelineSequence MapOwners(TimelineSequence sequence, Func<EffectInstance, EffectInstance> editEffect,
        Func<Clip, Clip>? editClip = null, Func<Track, Track>? editTrack = null)
    {
        var tracks = Map(sequence.Tracks, track =>
        {
            var effects = Map(track.Effects, editEffect);
            var clips = Map(track.Clips, clip =>
            {
                var generator = clip.Generator is { } source ? editEffect(source) : null;
                var filters = Map(clip.Effects, editEffect);
                var edited = generator == clip.Generator && filters == clip.Effects
                    ? clip : clip with { Generator = generator, Effects = filters };
                return editClip?.Invoke(edited) ?? edited;
            });
            var transitions = Map(track.Transitions, cut =>
            {
                var effect = editEffect(cut.Effect);
                return effect == cut.Effect ? cut : cut with { Effect = effect };
            });
            var edited = effects == track.Effects && clips == track.Clips && transitions == track.Transitions
                ? track : track with { Effects = effects, Clips = clips, Transitions = transitions };
            return editTrack?.Invoke(edited) ?? edited;
        });
        return tracks == sequence.Tracks ? sequence : sequence with { Tracks = tracks };
    }

    private static T[] Map<T>(T[] items, Func<T, T> change) where T : class
    {
        T[]? result = null;
        for (var i = 0; i < items.Length; i++)
        {
            var edited = change(items[i]);
            if (!ReferenceEquals(edited, items[i]))
            {
                result ??= [.. items];
                result[i] = edited;
            }
        }
        return result ?? items;
    }
}
