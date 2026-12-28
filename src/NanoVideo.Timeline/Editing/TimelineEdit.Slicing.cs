using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public static partial class TimelineEdit
{
    /// <summary>在时间线坐标切分片段。前段保留标识，两段均继承原有绑定。</summary>
    public static TimelineSequence Split(TimelineSequence sequence, Guid clipId, double time)
    {
        var track = Find(sequence, clipId);
        var clip = track.Clips.Single(c => c.Id == clipId);
        if (!double.IsFinite(time) || time <= clip.Start + EPSILON || time >= clip.End - EPSILON)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceSplitPosition"));
        }
        var splits = new List<(Guid Original, Guid Additional)>();
        var removed = new HashSet<Guid>();
        var edited = Slice(track, [(time, time)], splits, removed);
        return UpdateBindings(Commit(sequence, edited), splits, removed);
    }

    /// <summary>分离视频原声，同时保留同组时序、混音参数与素材引用。</summary>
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

        var audio = new Clip(Guid.NewGuid(), clip.Name, ClipKind.Audio, clip.Start, clip.Duration)
        {
            AssetId = clip.AssetId, SourceIn = clip.SourceIn, SourceDuration = clip.SourceDuration, Speed = clip.Speed,
            LocalOffset = clip.LocalOffset, LocalDuration = clip.LocalDuration, Volume = clip.Volume, Muted = clip.Muted,
            FadeIn = clip.FadeIn, FadeOut = clip.FadeOut, Curves = VolumeCurves(clip.Curves)
        };
        var detached = new Track(Guid.NewGuid(), clip.Name, TrackKind.Standard)
        {
            ParentId = source.ParentId, Clips = [audio], Volume = source.Volume, Muted = source.Muted,
            Solo = source.Solo, Curves = VolumeCurves(source.Curves)
        };
        var index = sequence.Tracks.Where(t => t.ParentId == source.ParentId).TakeWhile(t => t.Id != source.Id).Count();
        var muted = TimelineProperties.ChangeClip(sequence, clipId, c => c with
        {
            IncludeAudio = false, Curves = c.Curves.Where(curve => curve.Property != nameof(Clip.Volume)).ToArray()
        });
        var result = MoveTrack(TimelineProperties.AddTrack(muted, detached), detached.Id, detached.ParentId, index + 1);
        return ClipBindings.Split(result, clip.Id, audio.Id);
    }

    private static void CheckMode(bool ripple, bool overwrite)
    {
        if (ripple && overwrite)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceChooseEditMode"));
        }
    }

    private static List<(double Start, double End)> CoveredRanges(Clip[] clips)
    {
        var ranges = new List<(double Start, double End)>();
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

    private static Track Slice(Track track, List<(double Start, double End)> ranges,
        List<(Guid Original, Guid Additional)> splits, HashSet<Guid> removed)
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

            void AddFragment(double end)
            {
                if (end <= start + EPSILON)
                {
                    return;
                }
                var part = Retime(clip, start, end - start, false);
                if (clips.Count != first)
                {
                    part = part with
                    {
                        Id = Guid.NewGuid(),
                        Generator = part.Generator is null ? null : part.Generator with { Id = Guid.NewGuid() },
                        Effects = part.Effects.Select(effect => effect with { Id = Guid.NewGuid() }).ToArray()
                    };
                    splits.Add((clip.Id, part.Id));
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

    private static TimelineSequence UpdateBindings(TimelineSequence sequence,
        List<(Guid Original, Guid Additional)> splits, HashSet<Guid> removed)
    {
        foreach (var (original, additional) in splits)
        {
            sequence = ClipBindings.Split(sequence, original, additional);
        }
        return removed.Count > 0 ? ClipBindings.Remove(sequence, removed) : sequence;
    }
}
