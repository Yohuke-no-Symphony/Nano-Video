using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public static partial class TimelineEdit
{
    private static Dictionary<string, PropertyDriver[]> RetimeDrivers(Dictionary<string, PropertyDriver[]> drivers,
        double shift, double factor)
    {
        if (drivers.Count == 0 || shift == 0 && factor == 1 ||
            !drivers.Values.Any(items => items.Any(item => item.Bypass.Length > 0)))
        {
            return drivers;
        }
        double At(double time) => (time - shift) * factor;
        return drivers.ToDictionary(pair => pair.Key, pair => pair.Value.Select(item =>
            item.Bypass.Length == 0 ? item : item with
            {
                Bypass = item.Bypass.Select(range => new DriverInterval(At(range.In), At(range.Out))).ToArray()
            }).ToArray());
    }

    private static TimelineSequence RemapFragments(TimelineSequence sequence, List<ClipFragment> splits)
    {
        // 同一切口的所有同步轨共用一张映射表，避免后半段继续读取另一轨的前半段。
        var byObject = new Dictionary<Guid, (Dictionary<Guid, Guid> Ids, bool Preserve)>();
        foreach (var group in splits.GroupBy(split => split.Start))
        {
            var ids = group.SelectMany(split => split.Objects).ToDictionary();
            foreach (var (original, copy) in ids)
            {
                byObject.Add(copy, (ids, original == copy));
            }
        }
        foreach (var cut in sequence.Tracks.SelectMany(t => t.Transitions))
        {
            if (cut.Effect.Drivers.Count > 0 && byObject.TryGetValue(cut.LeftId, out var left))
            {
                byObject.Add(cut.Effect.Id, (left.Ids, true));
            }
        }
        sequence = ClipBindings.MapOwners(sequence, effect => effect, clip =>
            clip.Components.Length > 0 && byObject.TryGetValue(clip.Id, out var fragment) ? clip with
            {
                Components = clip.Components.Select(c => c.Copy(id => fragment.Ids.GetValueOrDefault(id, id))).ToArray()
            } : clip);
        return RewriteDrivers(sequence, (id, drivers) => byObject.TryGetValue(id, out var copy)
            ? PropertyDriver.Remap(drivers, copy.Ids, copy.Preserve) : drivers);
    }

    private static TimelineSequence MoveVolumeReferences(TimelineSequence sequence, Guid picture, Guid audio)
    {
        var volume = new PropertyReference(picture, nameof(Clip.Volume));
        return RewriteDrivers(sequence, (_, drivers) =>
            drivers.Values.Any(items => items.Any(item => item.Source == volume))
                ? PropertyDriver.Remap(drivers, preserveIds: true, mapSource: source =>
                    source == volume ? source with { ObjectId = audio } : source)
                : drivers);
    }

    private static TimelineSequence RewriteDrivers(TimelineSequence sequence,
        Func<Guid, Dictionary<string, PropertyDriver[]>, Dictionary<string, PropertyDriver[]>> rewrite)
    {
        return ClipBindings.MapOwners(sequence, effect =>
        {
            var drivers = rewrite(effect.Id, effect.Drivers);
            return drivers == effect.Drivers ? effect : effect with { Drivers = drivers };
        }, clip =>
        {
            var drivers = rewrite(clip.Id, clip.Drivers);
            return drivers == clip.Drivers ? clip : clip with { Drivers = drivers };
        }, track =>
        {
            var drivers = rewrite(track.Id, track.Drivers);
            return drivers == track.Drivers ? track : track with { Drivers = drivers };
        });
    }
}
