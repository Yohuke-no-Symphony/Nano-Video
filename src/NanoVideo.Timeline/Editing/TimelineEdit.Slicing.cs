using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public static partial class TimelineEdit
{
    /// <summary>Splits a clip in timeline coordinates. The first segment keeps its ID and both inherit the original bindings.</summary>
    public static TimelineSequence Split(TimelineSequence sequence, Guid clipId, VideoTime time)
    {
        var track = Find(sequence, clipId);
        var clip = track.Clips.Single(c => c.Id == clipId);
        if (!double.IsFinite(time) || time <= clip.Start + EPSILON || time >= clip.End - EPSILON)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceSplitPosition"));
        }
        var splits = new List<ClipFragment>();
        var removed = new HashSet<Guid>();
        var edited = Slice(track, [(time, time)], splits, removed);
        return UpdateBindings(Commit(sequence, edited), splits, removed);
    }

    /// <summary>Detaches the original video audio while preserving group timing, mix settings and asset references.</summary>
    public static TimelineSequence DetachAudio(TimelineSequence sequence, Guid clipId)
    {
        var source = Find(sequence, clipId);
        var clip = source.Clips.Single(c => c.Id == clipId);
        if (clip.Kind != ClipKind.Video || !clip.HasSound || clip.AssetId is null)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceNoOriginalAudio"));
        }
        static AnimationCurve[] VolumeCurves(AnimationCurve[] curves) =>
            curves.Where(c => c.Property == nameof(Clip.Volume)).Select(c => c with { Keys = [.. c.Keys] }).ToArray();
        static Dictionary<string, PropertyDriver[]> VolumeDrivers(Dictionary<string, PropertyDriver[]> drivers) =>
            drivers.TryGetValue(nameof(Clip.Volume), out var volume)
                ? PropertyDriver.Remap(new Dictionary<string, PropertyDriver[]> { [nameof(Clip.Volume)] = volume }) : [];
        static Dictionary<string, PropertyBake[]> VolumeBakes(Dictionary<string, PropertyBake[]> bakes) =>
            PropertyBake.Copy(bakes.Where(pair => pair.Key == nameof(Clip.Volume)));

        var audio = new Clip(Guid.NewGuid(), clip.Name, ClipKind.Audio, clip.Start, clip.Duration)
        {
            AssetId = clip.AssetId, SourceIn = clip.SourceIn, SourceDuration = clip.SourceDuration, Speed = clip.Speed,
            ExtendSource = clip.ExtendSource,
            LocalOffset = clip.LocalOffset, LocalDuration = clip.LocalDuration, Volume = clip.Volume, Muted = clip.Muted,
            FadeIn = clip.FadeIn, FadeOut = clip.FadeOut, Curves = VolumeCurves(clip.Curves),
            Drivers = VolumeDrivers(clip.Drivers), Bakes = VolumeBakes(clip.Bakes)
        };
        var detached = new Track(Guid.NewGuid(), clip.Name, TrackKind.Standard)
        {
            ParentId = source.ParentId, Clips = [audio], Volume = source.Volume, Muted = source.Muted,
            Solo = source.Solo, Curves = VolumeCurves(source.Curves), Drivers = VolumeDrivers(source.Drivers),
            Bakes = VolumeBakes(source.Bakes)
        };
        var index = sequence.Tracks.Where(t => t.ParentId == source.ParentId).TakeWhile(t => t.Id != source.Id).Count();
        var muted = TimelineProperties.ChangeClip(sequence, clipId, c => c with
        {
            IncludeAudio = false, Curves = c.Curves.Where(curve => curve.Property != nameof(Clip.Volume)).ToArray(),
            Drivers = c.Drivers.Where(pair => pair.Key != nameof(Clip.Volume)).ToDictionary(),
            Bakes = c.Bakes.Where(pair => pair.Key != nameof(Clip.Volume)).ToDictionary()
        });
        var result = MoveTrack(TimelineProperties.AddTrack(muted, detached), detached.Id, detached.ParentId, index + 1);
        return MoveVolumeReferences(ClipBindings.Split(result, clip.Id, audio.Id), clip.Id, audio.Id);
    }

    private static void CheckMode(bool ripple, bool overwrite)
    {
        if (ripple && overwrite)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceChooseEditMode"));
        }
    }

    private static List<(VideoTime Start, VideoTime End)> CoveredRanges(Clip[] clips)
    {
        var ranges = new List<(VideoTime Start, VideoTime End)>();
        foreach (var clip in clips)
        {
            if (ranges.Count == 0 || ranges[^1].End < clip.Start - EPSILON)
            {
                ranges.Add((clip.Start, clip.End));
            }
            else
            {
                var last = ranges[^1];
                ranges[^1] = (last.Start, Math.Max(last.End, clip.End));
            }
        }
        return ranges;
    }

    private static Track Slice(Track track, List<(VideoTime Start, VideoTime End)> ranges,
        List<ClipFragment> splits, HashSet<Guid> removed)
    {
        var clips = new List<Clip>();
        var tails = new Dictionary<Guid, Guid>();
        var cursor = 0;
        foreach (var clip in Ordered(track))
        {
            while (cursor < ranges.Count && ranges[cursor].End <= clip.Start + EPSILON)
            {
                cursor++;
            }
            if (cursor == ranges.Count || ranges[cursor].Start >= clip.End - EPSILON)
            {
                clips.Add(clip);
                continue;
            }
            var first = clips.Count;
            var start = clip.Start;
            var retainedEffects = new HashSet<Guid>();
            for (var i = cursor; i < ranges.Count && ranges[i].Start < clip.End - EPSILON; i++)
            {
                AddFragment(ranges[i].Start);
                start = ranges[i].End;
            }
            AddFragment(clip.End);
            if (first == clips.Count)
            {
                removed.Add(clip.Id);
            }

            void AddFragment(VideoTime end)
            {
                if (end <= start + EPSILON)
                {
                    return;
                }
                var part = Retime(clip, start, end - start, false);
                // Preserve the outer edges on split to avoid adding two fades at the new cut.
                if (part.Effects.Any(e => e.Stage == ComponentStage.Transition))
                {
                    part = part with
                    {
                        Effects = part.Effects.Where(e => (e.Role != EffectRole.Entrance || start <= clip.Start + EPSILON)
                            && (e.Role != EffectRole.Exit || end >= clip.End - EPSILON)).ToArray()
                    };
                }
                if (clips.Count == first)
                {
                    if (part.Generator is { } generator)
                    {
                        retainedEffects.Add(generator.Id);
                    }
                    retainedEffects.UnionWith(part.Effects.Select(e => e.Id));
                    retainedEffects.UnionWith((part.SuspendedGenerators ?? []).Select(e => e.Id));
                }
                else
                {
                    var copy = Guid.NewGuid();
                    var objects = new Dictionary<Guid, Guid> { [clip.Id] = copy };
                    foreach (var component in part.Components)
                    {
                        objects.Add(component.Id, Guid.NewGuid());
                    }
                    EffectInstance CopyEffect(EffectInstance effect)
                    {
                        // Effects present only in the second segment retain their original instances and external references.
                        var id = retainedEffects.Add(effect.Id) ? effect.Id : Guid.NewGuid();
                        objects.Add(effect.Id, id);
                        return effect with { Id = id };
                    }
                    part = part with
                    {
                        Id = copy, Generator = part.Generator is null ? null : CopyEffect(part.Generator),
                        SuspendedGenerators = part.SuspendedGenerators?.Select(CopyEffect).ToArray(),
                        SuspendedOverrides = part.SuspendedOverrides?.Select(p => p with { Edit = p.Edit.Copy() }).ToArray(),
                        Effects = part.Effects.Select(CopyEffect).ToArray()
                    };
                    part = part with { InspectorOrder = ComponentOrderKey.Remap(part.InspectorOrder, objects) };
                    splits.Add(new(clip.Id, part.Id, start, objects));
                    tails[clip.Id] = part.Id;
                }
                clips.Add(part);
            }
        }
        var cuts = new List<Transition>();
        if (track.Transitions.Length > 0)
        {
            var starts = track.Clips.ToDictionary(c => c.Id, c => c.Start);
            foreach (var cut in track.Transitions)
            {
                var start = starts[cut.RightId];
                var end = start + cut.Duration;
                if (ranges.Any(r => r.Start <= start + EPSILON && r.End >= end - EPSILON))
                {
                    continue;
                }
                if (ranges.Any(r => r.Start < end - EPSILON && r.End > start + EPSILON))
                {
                    throw new InvalidOperationException(LanguageCatalog.Get("SequenceSplitTransition"));
                }
                cuts.Add(tails.TryGetValue(cut.LeftId, out var id) ? cut with { LeftId = id } : cut);
            }
        }
        return track with { Clips = [.. clips], Transitions = [.. cuts] };
    }

    private static TimelineSequence UpdateBindings(TimelineSequence sequence, List<ClipFragment> splits, HashSet<Guid> removed,
        List<Clip>? shiftedClips = null)
    {
        if (splits.Count > 0)
        {
            sequence = RemapFragments(sequence, splits, shiftedClips);
            foreach (var split in splits)
            {
                sequence = ClipBindings.Split(sequence, split.Original, split.Additional);
                sequence = CopyBlackboardBindings(sequence, split.Objects);
            }
        }
        return removed.Count > 0 ? ClipBindings.Remove(sequence, removed) : sequence;
    }
}
