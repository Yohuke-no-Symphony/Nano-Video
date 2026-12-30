using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

public static partial class TimelineEdit
{
    /// <summary>Places a source selection on the target track. Only explicit inserts split the target and sync tracks and make room for the full selection.</summary>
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
            // In gaps on sync tracks, no new clip covers the first segment. Adjust the end on the left side of the cut too.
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

            // A zero-width cut preserves both adjacent clips and the entire transition. Split all tracks in pre-insertion coordinates.
            var divided = Slice(track, [(clip.Start, clip.Start)], splits, removed);
            var shifted = divided.Clips.Select(Shift).ToArray();
            edited = Commit(edited, divided with { Clips = shifted });
        }
        return UpdateBindings(Insert(edited, trackId, clip), splits, removed, shiftedClips);
    }

    // Correct only floating-point drift at frame boundaries. Preserve sample-accurate selections between frames.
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
        // The interval excludes its end. Rounding the sum upward would leave the clip visible in the next frame.
        var duration = end - start;
        return clip with { Start = start, Duration = start + duration > end ? Math.BitDecrement(duration) : duration };
    }
}
