using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Edits keys in batches on one timeline. Finds all keys in the original snapshot before validating each resulting curve.</summary>
public static class KeyframeBatch
{
    private const double TOLERANCE = 1e-7;

    public static KeyframeSample[] Copy(TimelineSequence sequence, IEnumerable<KeyframeAddress> keys, VideoTime end)
    {
        var addresses = keys.Distinct().ToArray();
        var owners = KeyframeChannel.Index(sequence, end, addresses.Select(a => a.Target.ObjectId));
        return addresses.Select(address =>
        {
            if (!owners.TryGetValue(address.Target.ObjectId, out var owner) ||
                owner.Curves.FirstOrDefault(c => c.Property == address.Target.Property)?.KeyAt(address.LocalTime) is not { } key ||
                key.Time != address.LocalTime)
            {
                throw Invalid();
            }
            return new KeyframeSample(address, key, owner.Start + key.Time);
        }).ToArray();
    }

    public static TimelineSequence Move(TimelineSequence sequence, IEnumerable<KeyframeAddress> keys,
        VideoTime delta, VideoTime end)
    {
        var edits = Copy(sequence, keys, end).ToDictionary(item => item.Address,
            item => (Keyframe?)(item.Key with { Time = item.Key.Time + delta }));
        return Edit(sequence, edits, end);
    }

    public static TimelineSequence Delete(TimelineSequence sequence, IEnumerable<KeyframeAddress> keys, VideoTime end) =>
        Edit(sequence, keys.Distinct().ToDictionary(address => address, _ => (Keyframe?)null), end);

    public static TimelineSequence Edit(TimelineSequence sequence,
        IReadOnlyDictionary<KeyframeAddress, Keyframe?> edits, VideoTime end) =>
        Apply(sequence, edits, end, false);

    public static TimelineSequence Paste(TimelineSequence sequence, IReadOnlyList<KeyframeSample> samples,
        VideoTime position, VideoTime end, out KeyframeAddress[] inserted)
    {
        inserted = [];
        if (samples.Count == 0)
        {
            return sequence;
        }
        var owners = KeyframeChannel.Index(sequence, end, samples.Select(item => item.Address.Target.ObjectId));
        var first = samples.Min(item => item.Position);
        var additions = new Dictionary<KeyframeAddress, Keyframe?>();
        foreach (var sample in samples)
        {
            if (!owners.TryGetValue(sample.Address.Target.ObjectId, out var owner))
            {
                throw Invalid();
            }
            var time = position - owner.Start + (sample.Position - first);
            var target = sample.Address with { LocalTime = time };
            if (!additions.TryAdd(target, sample.Key with { Time = time }))
            {
                throw Duplicate();
            }
        }
        var result = Apply(sequence, additions, end, true);
        inserted = [.. additions.Keys];
        return result;
    }

    private static TimelineSequence Apply(TimelineSequence sequence,
        IReadOnlyDictionary<KeyframeAddress, Keyframe?> edits, VideoTime end, bool insert)
    {
        if (edits.Count == 0)
        {
            return sequence;
        }
        if (!double.IsFinite(end) || end < 0)
        {
            throw Invalid();
        }
        var owners = KeyframeChannel.Index(sequence, end, edits.Keys.Select(a => a.Target.ObjectId));
        var result = sequence;
        foreach (var target in edits.GroupBy(item => item.Key.Target.ObjectId))
        {
            if (!owners.TryGetValue(target.Key, out var owner))
            {
                throw Invalid();
            }
            var curves = owner.Curves.ToList();
            var changed = false;
            foreach (var group in target.GroupBy(item => item.Key.Target.Property))
            {
                var index = curves.FindIndex(c => c.Property == group.Key);
                if (string.IsNullOrEmpty(group.Key) || index < 0 && !insert)
                {
                    throw Invalid();
                }
                var previous = index < 0 ? [] : curves[index].Keys;
                var updates = group.ToDictionary(item => item.Key.LocalTime, item => item.Value);
                var retained = insert ? previous : previous.Where(key => !updates.ContainsKey(key.Time)).ToArray();
                if (!insert && previous.Length - retained.Length != updates.Count)
                {
                    throw Invalid();
                }
                var added = updates.Values.OfType<Keyframe>().ToArray();
                var channels = previous.FirstOrDefault()?.Channels ?? added.FirstOrDefault()?.Channels;
                if (added.Any(key => !key.IsValid || key.Channels != channels || key.Time < 0 ||
                    key.Time > owner.Duration || owner.Start + key.Time > end + TOLERANCE))
                {
                    throw Invalid();
                }
                var final = retained.Concat(added).OrderBy(key => key.Time).ToArray();
                if (previous.SequenceEqual(final))
                {
                    if (insert)
                    {
                        throw Duplicate();
                    }
                    continue;
                }
                // Older vector curves can have nearly coincident keys. Preserve both when neither was edited.
                var moved = added.Select(key => key.Time).ToHashSet();
                for (var i = 1; i < final.Length; i++)
                {
                    if (final[i].Time - final[i - 1].Time < TOLERANCE &&
                        (moved.Contains(final[i].Time) || moved.Contains(final[i - 1].Time)))
                    {
                        throw Duplicate();
                    }
                }
                changed = true;
                if (final.Length == 0)
                {
                    curves.RemoveAt(index);
                }
                else if (index < 0)
                {
                    curves.Add(new(group.Key, final));
                }
                else
                {
                    curves[index] = new(group.Key, final);
                }
            }
            if (changed)
            {
                result = owner.Replace(result, [.. curves]);
            }
        }
        return result;
    }

    private static InvalidOperationException Invalid() => new(LanguageCatalog.Get("SequenceInvalidKeyframe"));
    private static InvalidOperationException Duplicate() => new(LanguageCatalog.Get("SequenceDuplicateKeyframe"));
}
