using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Computes composition times for all targets before validating final tracks, chapters and local keyframes together. Unselected objects stay in place.</summary>
public static class BeatFollow
{
    private const double EPSILON = 1e-8;

    public static TimelineSequence Apply(TimelineSequence sequence, BeatFollowTargets targets, BeatSource before,
        BeatSource after, FrameRate rate, int sampleRate, ICollection<BeatFollowMove> preview)
    {
        if (targets.IsEmpty)
        {
            return sequence;
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        var end = new TimelineEngine(sequence).Duration;
        var clips = sequence.Tracks.SelectMany(t => t.Clips).ToDictionary(c => c.Id);
        var chapters = sequence.Markers.Where(m => m.Kind == MarkerKind.Chapter).ToDictionary(m => m.Id);
        var clock = rate.Numerator / (double)rate.Denominator;
        var keys = KeyframeBatch.Copy(sequence, targets.Keys, end);
        var owners = KeyframeChannel.Index(sequence, end, keys.Select(key => key.Address.Target.ObjectId));

        BeatFollowMove Move(string label, double time, bool audio = false)
        {
            try
            {
                var seconds = after.TimeAt(before.RelativeBeat(time));
                var precision = audio ? sampleRate : clock;
                var next = Math.Round(seconds * precision, MidpointRounding.AwayFromZero) / precision;
                if (next < after.Clip.Start - EPSILON || next >= after.Clip.End || next > end)
                {
                    throw new InvalidOperationException(LanguageCatalog.Get("BeatFollowOutOfBounds"));
                }
                var move = new BeatFollowMove(label, time, next);
                preview.Add(move);
                return move;
            }
            catch (InvalidOperationException error)
            {
                throw Conflict(label, time, error.Message);
            }
        }

        var starts = targets.Clips.Distinct().ToDictionary(id => id, id =>
        {
            if (!clips.TryGetValue(id, out var clip))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));
            }
            if (id == before.Clip.Id || id == after.Clip.Id)
            {
                throw Conflict(clip.Name, clip.Start, LanguageCatalog.Get("BeatFollowSelf"));
            }
            var move = Move(clip.Name, clip.Start, clip.Kind == ClipKind.Audio);
            if (move.After + clip.Duration > end + EPSILON)
            {
                throw Conflict(clip.Name, move.After, LanguageCatalog.Get("BeatFollowOutOfBounds"));
            }
            return move;
        });
        var chapterTimes = targets.Chapters.Distinct().ToDictionary(id => id, id =>
            chapters.TryGetValue(id, out var chapter) ? Move(chapter.Name, chapter.Start) :
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidMarker")));
        var keyTimes = keys.ToDictionary(key => key.Address, key =>
        {
            var owner = owners[key.Address.Target.ObjectId];
            var name = $"{owner.Clip?.Name ?? owner.Track.Name} · {key.Address.Target.Property}";
            return Move(name, key.Position, owner.Clip?.Kind == ClipKind.Audio);
        });

        var result = sequence;
        foreach (var track in sequence.Tracks.Where(t => t.Clips.Any(c => starts.ContainsKey(c.Id))))
        {
            var affected = track.Clips.Where(c => starts.ContainsKey(c.Id)).Select(c => starts[c.Id]);
            var edited = track.Clips.Select(clip => starts.TryGetValue(clip.Id, out var move)
                ? clip with { Start = move.After } : clip).OrderBy(c => c.Start).ToArray();
            try
            {
                result = TimelineProperties.ChangeTrack(result, track.Id, item => item with { Clips = edited });
            }
            catch (InvalidOperationException error)
            {
                throw Conflicts(affected, error.Message);
            }
        }
        if (starts.Count > 0 && Math.Abs(new TimelineEngine(result).Duration - end) > EPSILON)
        {
            throw Conflicts(starts.Values, LanguageCatalog.Get("BeatFollowOutOfBounds"));
        }
        if (chapterTimes.Count > 0)
        {
            result = result with { Markers = result.Markers.Where(item => !chapterTimes.ContainsKey(item.Id)).ToArray() };
            foreach (var (id, move) in chapterTimes)
            {
                var collision = result.Markers.FirstOrDefault(item => item.Kind == MarkerKind.Chapter &&
                    Math.Abs(item.Start - move.After) < .000001);
                if (collision != null)
                {
                    throw Conflict(move.Name, move.After, LanguageCatalog.Format("BeatFollowChapterOccupied", collision.Name));
                }
                result = TimelineProperties.SetMarker(result, chapters[id] with { Start = move.After });
            }
        }
        if (keys.Length == 0)
        {
            return result;
        }

        // Convert selected keys once from original global time. If the host moved, subtract its final start and effect offset.
        var updated = KeyframeChannel.Index(result, end, owners.Keys);
        var edits = new Dictionary<KeyframeAddress, Keyframe?>();
        foreach (var key in keys)
        {
            var owner = updated[key.Address.Target.ObjectId];
            var move = keyTimes[key.Address];
            var local = move.After - owner.Start;
            if (local < -EPSILON || local > owner.Duration + EPSILON)
            {
                throw Conflict(move.Name, move.After, LanguageCatalog.Get("BeatFollowOutOfBounds"));
            }
            edits.Add(key.Address, key.Key with { Time = Math.Clamp(local, 0, owner.Duration) });
        }
        try
        {
            return KeyframeBatch.Edit(result, edits, end);
        }
        catch (InvalidOperationException error)
        {
            throw Conflicts(keyTimes.Values, error.Message);
        }
    }

    private static InvalidOperationException Conflicts(IEnumerable<BeatFollowMove> moves, string message) =>
        new(string.Join(Environment.NewLine, moves.Select(move => Conflict(move.Name, move.After, message).Message)));

    private static InvalidOperationException Conflict(string name, double time, string message) =>
        new(LanguageCatalog.Format("BeatFollowConflict", name, time, message));
}
