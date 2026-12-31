using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

public static partial class TimelineEdit
{
    private static IEnumerable<RigParameterBinding> RigInputs(Clip clip) =>
        (clip.Rig?.Parameters ?? []).Concat((clip.SuspendedRigs ?? []).SelectMany(r => r.Instance.Parameters));

    // An object can temporarily leave its track or survive only to the right of a cut. Check lost sources only in the final snapshot.
    private static TimelineSequence ProtectSources(TimelineSequence before, TimelineSequence after)
    {
        static IEnumerable<Guid> Sources(Track track) => track.Clips.Select(c => c.Id)
            .Concat(track.Clips.SelectMany(c => c.Components).Select(c => c.Id))
            .Concat(TimelineProperties.Instances(track).Select(e => e.Id));

        var changed = before.Tracks.Zip(after.Tracks).Where(pair => !ReferenceEquals(pair.First, pair.Second)).ToArray();
        var removed = changed.SelectMany(pair => Sources(pair.First)).ToHashSet();
        removed.ExceptWith(changed.SelectMany(pair => Sources(pair.Second)));
        if (removed.Count == 0)
        {
            return after;
        }

        bool Missing(PropertyDriver driver) => driver.Source is { } source && removed.Contains(source.ObjectId) ||
            driver.ControllerId is { } controller && removed.Contains(controller);
        bool UsesSource(Dictionary<string, PropertyDriver[]> drivers) => drivers.Values.Any(group => group.Any(Missing));
        bool UsesObject(ScriptComponent component) =>
            component.Objects.Values.Any(removed.Contains) || component.Music.Values.Any(Missing);

        foreach (var track in after.Tracks)
        {
            if (UsesSource(track.Drivers) || track.Components.Any(UsesObject) ||
                track.Clips.Any(c => UsesSource(c.Drivers) || c.Components.Any(UsesObject) ||
                    RigInputs(c).Any(p => p.Source == RigParameterSource.Component && removed.Contains(p.SourceId))) ||
                TimelineProperties.Instances(track).Any(e => UsesSource(e.Drivers)))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("TimelineSourceInUse"));
            }
        }
        return after with { Blackboard = after.Blackboard.WithoutOwners(removed) };
    }

    private static Dictionary<string, PropertyDriver[]> RetimeDrivers(Dictionary<string, PropertyDriver[]> drivers,
        VideoTime shift, double factor)
    {
        if (drivers.Count == 0 || shift == 0 && factor == 1 ||
            !drivers.Values.Any(items => items.Any(item => item.Bypass.Length > 0)))
        {
            return drivers;
        }
        VideoTime At(VideoTime time) => (time - shift) * factor;
        return drivers.ToDictionary(pair => pair.Key, pair => pair.Value.Select(item =>
            item.Bypass.Length == 0 ? item : item with
            {
                Bypass = item.Bypass.Select(range => new DriverInterval(At(range.In), At(range.Out))).ToArray()
            }).ToArray());
    }

    private static TimelineSequence RemapFragments(TimelineSequence sequence, List<ClipFragment> splits,
        List<Clip>? shiftedClips)
    {
        // Use one mapping for all sync tracks at this cut so later segments cannot keep reading earlier segments on other tracks.
        var byObject = new Dictionary<Guid, (Dictionary<Guid, Guid> Ids, bool Preserve)>();
        foreach (var group in splits.GroupBy(split => split.Start))
        {
            var ids = group.SelectMany(split => split.Objects).ToDictionary();
            foreach (var (original, copy) in ids)
            {
                byObject.Add(copy, (ids, original == copy));
            }
            // An explicit insert has one cut. Clips shifted as a whole retain their identity but must read sources after the cut.
            if (shiftedClips is not null)
            {
                foreach (var clip in shiftedClips)
                {
                    if (!byObject.TryAdd(clip.Id, (ids, true)))
                    {
                        continue;
                    }
                    if (clip.Generator is { } generator)
                    {
                        byObject.Add(generator.Id, (ids, true));
                    }
                    foreach (var effect in clip.Effects)
                    {
                        byObject.Add(effect.Id, (ids, true));
                    }
                }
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
        {
            if (!byObject.TryGetValue(clip.Id, out var fragment) || clip.Components.Length == 0 && !RigInputs(clip).Any())
            {
                return clip;
            }
            Guid Map(Guid id) => fragment.Ids.GetValueOrDefault(id, id);
            return clip with
            {
                Components = clip.Components.Select(c => c.Copy(Map, fragment.Preserve)).ToArray(),
                Rig = clip.Rig?.Remap(Map),
                SuspendedRigs = clip.SuspendedRigs?.Select(r => r with { Instance = r.Instance.Remap(Map) }).ToArray()
            };
        });
        return RewriteDrivers(sequence, (id, drivers) => drivers.Count > 0 && byObject.TryGetValue(id, out var copy)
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
