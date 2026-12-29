using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

public static partial class TimelineEdit
{
    /// <summary>将源选段放到目标轨。仅显式插入会在目标轨和同步轨上同时切分并留出选段时长。</summary>
    public static TimelineSequence PlaceSource(TimelineSequence sequence, Guid trackId, Clip clip, SourcePlacement mode,
        FrameRate? frameRate = null)
    {
        clip = AlignSourceEdges(clip, frameRate);
        switch (mode)
        {
            case SourcePlacement.Place:
                return Insert(sequence, trackId, clip);
            case SourcePlacement.Overwrite:
                return Insert(sequence, trackId, clip, overwrite: true);
            case SourcePlacement.Insert:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }

        var target = Get(sequence, trackId);
        var splits = new List<ClipFragment>();
        var shiftedClips = new List<Clip>();
        var removed = new HashSet<Guid>();
        var edited = sequence;
        Clip Shift(Clip existing)
        {
            if (existing.Start >= clip.Start - EPSILON)
            {
                shiftedClips.Add(existing);
                return AlignSourceEdges(existing with { Start = existing.Start + clip.Duration }, frameRate);
            }
            // 同步轨在空隙中没有新片段遮挡前半段，需要同时校正切口左侧的终点。
            return Math.Abs(existing.End - clip.Start) < EPSILON ? AlignSourceEdges(existing, frameRate) : existing;
        }

        foreach (var track in sequence.Tracks)
        {
            if (track.Id != target.Id && (!track.SyncLock || track.Kind != TrackKind.Standard))
            {
                continue;
            }
            if (TimelineProperties.IsLocked(sequence, track))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceTrackLocked"));
            }
            if (!track.Clips.Any(c => c.End > clip.Start + EPSILON))
            {
                continue;
            }

            // 零宽切口保留两侧片段和完整转场。所有轨道都按插入前的坐标切分。
            var divided = Slice(track, [(clip.Start, clip.Start)], splits, removed);
            var shifted = divided.Clips.Select(Shift).ToArray();
            edited = Commit(edited, divided with { Clips = shifted });
        }
        return UpdateBindings(Insert(edited, trackId, clip), splits, removed, shiftedClips);
    }

    // 只消除帧边界的浮点误差，保留精确到采样的非整帧选择。
    private static Clip AlignSourceEdges(Clip clip, FrameRate? rate)
    {
        if (rate is null)
        {
            return clip;
        }
        double Edge(double seconds)
        {
            var frame = Math.Round(seconds * rate.Numerator / rate.Denominator);
            var aligned = frame * rate.Denominator / rate.Numerator;
            return Math.Abs(seconds - aligned) < EPSILON ? aligned : seconds;
        }

        var start = Edge(clip.Start);
        var end = Edge(clip.End);
        if (end <= start || start == clip.Start && end == clip.End)
        {
            return clip;
        }
        // 左闭右开。若相加向上舍入，下一帧会残留本片段。
        var duration = end - start;
        return clip with { Start = start, Duration = start + duration > end ? Math.BitDecrement(duration) : duration };
    }
}
