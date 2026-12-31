using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Edits an independent result curve in seconds local to the property host. Preserves original animation and drivers.</summary>
public static class DriverBake
{
    public static IReadOnlyList<PropertyBake> Get(TimelineSequence sequence, PropertyReference address)
    {
        foreach (var (_, id, bakes) in Owners(sequence))
        {
            if (id == address.ObjectId)
            {
                return bakes.GetValueOrDefault(address.Property, []);
            }
        }
        return [];
    }

    public static IEnumerable<(PropertyReference Address, PropertyBake Bake)> Enumerate(TimelineSequence sequence)
    {
        foreach (var (_, id, bakes) in Owners(sequence))
        {
            foreach (var (property, layers) in bakes)
            {
                foreach (var layer in layers)
                {
                    yield return (new(id, property), layer);
                }
            }
        }
    }

    public static bool CanRestore(TimelineSequence sequence, PropertyReference address) =>
        Get(sequence, address).Count > 0;

    public static TimelineSequence Restore(TimelineSequence sequence, PropertyReference address) =>
        CanRestore(sequence, address) ? Set(sequence, address, Editable(sequence, address), []) : sequence;

    /// <summary>Uses sampled results over a half-open interval and samples the endpoint as the final interpolation anchor.</summary>
    public static TimelineSequence Apply(TimelineSequence sequence, PropertyReference address, VideoTime localStart,
        VideoTime localEnd, double samplesPerSecond, Func<double, PropertyValue> sampleAtLocalSeconds)
    {
        ArgumentNullException.ThrowIfNull(sampleAtLocalSeconds);
        return ApplyAsync(sequence, address, localStart, localEnd, samplesPerSecond,
            (time, _) => ValueTask.FromResult(sampleAtLocalSeconds(time))).GetAwaiter().GetResult();
    }

    public static async ValueTask<TimelineSequence> ApplyAsync(TimelineSequence sequence, PropertyReference address,
        VideoTime localStart, VideoTime localEnd, double samplesPerSecond,
        Func<double, CancellationToken, ValueTask<PropertyValue>> sampleAtLocalSeconds, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(sampleAtLocalSeconds);
        if (!double.IsFinite(localStart))
        {
            throw new ArgumentOutOfRangeException(nameof(localStart));
        }
        if (!double.IsFinite(localEnd) || localEnd <= localStart)
        {
            throw new ArgumentOutOfRangeException(nameof(localEnd));
        }
        var count = Math.Ceiling((localEnd - localStart) * samplesPerSecond);
        if (!double.IsFinite(samplesPerSecond) || samplesPerSecond <= 0 || count > Array.MaxLength - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(samplesPerSecond));
        }
        var owner = Editable(sequence, address);
        var first = await Sample(localStart).ConfigureAwait(false);
        var keys = new List<Keyframe>[first.Count];
        for (var axis = 0; axis < first.Count; axis++)
        {
            keys[axis] = [new(localStart, first[axis])];
        }
        for (var index = 1; index < count; index++)
        {
            var time = localStart + index / samplesPerSecond;
            if (time >= localEnd)
            {
                break;
            }
            if (time <= keys[0][^1].Time)
            {
                throw new ArgumentOutOfRangeException(nameof(samplesPerSecond));
            }
            await Add(time).ConfigureAwait(false);
        }
        await Add(localEnd).ConfigureAwait(false);
        var channels = keys.Select(channel => new AnimationCurve(address.Property, [.. channel])).ToArray();
        var layers = new List<PropertyBake> { new(new(localStart, localEnd), channels) };
        foreach (var old in owner.GetValueOrDefault(address.Property, []))
        {
            if (old.Range.Out <= localStart || localEnd <= old.Range.In)
            {
                layers.Add(old);
                continue;
            }
            if (old.Range.In < localStart)
            {
                layers.Add(Slice(old, old.Range.In, localStart));
            }
            if (localEnd < old.Range.Out)
            {
                layers.Add(Slice(old, localEnd, old.Range.Out));
            }
        }
        return Set(sequence, address, owner, layers.OrderBy(layer => layer.Range.In).ToArray());

        async ValueTask<PropertyValue> Sample(VideoTime time)
        {
            token.ThrowIfCancellationRequested();
            var result = await sampleAtLocalSeconds(time, token).ConfigureAwait(false);
            return result.IsValid ? result : throw Invalid();
        }

        async ValueTask Add(VideoTime time)
        {
            var value = await Sample(time).ConfigureAwait(false);
            if (value.Count != first.Count)
            {
                throw Invalid();
            }
            for (var axis = 0; axis < first.Count; axis++)
            {
                keys[axis].Add(new(time, value[axis]));
            }
        }
    }

    public static TimelineSequence SetKey(TimelineSequence sequence, PropertyReference address, VideoTime localTime,
        PropertyValue value) => EditKey(sequence, address, localTime, value);

    public static TimelineSequence RemoveKey(TimelineSequence sequence, PropertyReference address, VideoTime localTime) =>
        EditKey(sequence, address, localTime, null);

    private static TimelineSequence EditKey(TimelineSequence sequence, PropertyReference address, VideoTime time,
        PropertyValue? value)
    {
        var owner = Editable(sequence, address);
        var layers = owner.GetValueOrDefault(address.Property, []);
        var index = Array.FindLastIndex(layers, layer => layer.Range.In <= time && time <= layer.Range.Out);
        if (index < 0 || value is { } sample && (!sample.IsValid || sample.Count != layers[index].Channels.Length))
        {
            throw Invalid();
        }
        var layer = layers[index];
        var key = layer.Channels[0].KeyAt(time);
        if (value is null)
        {
            if (key is null)
            {
                return sequence;
            }
            if (key.Time == layer.Range.In || key.Time == layer.Range.Out)
            {
                throw Invalid();
            }
        }
        var channels = layer.Channels.Select((curve, axis) =>
        {
            var keys = key is null
                ? curve.Keys.Append(new(time, value!.Value[axis])).OrderBy(item => item.Time).ToArray()
                : value.HasValue
                    ? curve.Keys.Select(item => item.Time == key.Time ? item with { Value = value.Value[axis] } : item).ToArray()
                    : curve.Keys.Where(item => item.Time != key.Time).ToArray();
            return curve with { Keys = keys };
        }).ToArray();
        var edited = layers.ToArray();
        edited[index] = layer with { Channels = channels };
        return Set(sequence, address, owner, edited);
    }

    private static PropertyBake Slice(PropertyBake original, VideoTime start, VideoTime end)
    {
        // Use curve splitting to restore derivatives at cut points so overlapping conversions preserve easing outside the selection.
        var bounds = new AnimationCurve(string.Empty, [new(start, 0), new(end, 0)]);
        var channels = original.Channels.Select(curve =>
        {
            var split = AnimationCurve.Merge(curve.Property, curve, bounds, default);
            var keys = split.Keys.Where(key => start <= key.Time && key.Time <= end)
                .Select(key => key.Component(0)).ToArray();
            return curve with { Keys = keys };
        }).ToArray();
        return new(new(start, end), channels);
    }

    private static IEnumerable<(Track Track, Guid Id, Dictionary<string, PropertyBake[]> Bakes)> Owners(
        TimelineSequence sequence)
    {
        foreach (var track in sequence.Tracks)
        {
            yield return (track, track.Id, track.Bakes);
            foreach (var effect in track.Effects)
            {
                yield return (track, effect.Id, effect.Bakes);
            }
            foreach (var transition in track.Transitions)
            {
                yield return (track, transition.Effect.Id, transition.Effect.Bakes);
            }
            foreach (var clip in track.Clips)
            {
                yield return (track, clip.Id, clip.Bakes);
                if (clip.Generator is { } generator)
                {
                    yield return (track, generator.Id, generator.Bakes);
                }
                foreach (var effect in clip.Effects)
                {
                    yield return (track, effect.Id, effect.Bakes);
                }
            }
        }
    }

    private static Dictionary<string, PropertyBake[]> Editable(TimelineSequence sequence, PropertyReference address)
    {
        foreach (var (track, id, bakes) in Owners(sequence))
        {
            if (id != address.ObjectId)
            {
                continue;
            }
            if (TimelineProperties.IsLocked(sequence, track))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceLockedTrack"));
            }
            return bakes;
        }
        throw new InvalidDataException(LanguageCatalog.Format("DriverMissing", address));
    }

    private static TimelineSequence Set(TimelineSequence sequence, PropertyReference address,
        Dictionary<string, PropertyBake[]> owner, PropertyBake[] layers)
    {
        var edited = new Dictionary<string, PropertyBake[]>(owner);
        if (layers.Length == 0)
        {
            edited.Remove(address.Property);
        }
        else
        {
            edited[address.Property] = layers;
        }
        var next = ClipBindings.MapOwners(sequence,
            effect => effect.Id == address.ObjectId ? effect with { Bakes = edited } : effect,
            clip => clip.Id == address.ObjectId ? clip with { Bakes = edited } : clip,
            track => track.Id == address.ObjectId ? track with { Bakes = edited } : track);
        PropertyFrame.Validate(next);
        return next;
    }

    private static InvalidOperationException Invalid() => new(LanguageCatalog.Get("SequenceInvalidKeyframe"));
}
