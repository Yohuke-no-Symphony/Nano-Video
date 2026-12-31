using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed class TimelineEngine
{
    private readonly TrackIndex[] layers;
    private readonly TimelineMarker[] chapters;
    private readonly TimelineMarker[] markers;

    public TimelineEngine(TimelineSequence sequence)
    {
        Sequence = sequence;
        Blackboard = BlackboardSnapshot.From(sequence.Blackboard);
        HasDrivers = PropertyBindings.HasDrivers(sequence);
        var audible = sequence.AudibleTracks().Select(t => t.Id).ToHashSet();
        layers = sequence.Tracks.Select(t => new TrackIndex(t, sequence.Hierarchy(t).All(parent => parent.Visible)))
            .Where(index => index.PictureVisible || index.Track.Clips.Any(c => c.HasSound || c.Kind == ClipKind.Midi))
            .ToArray();
        Duration = layers.SelectMany(index => index.Track.Clips.Where(c =>
                c.HasPicture && index.PictureVisible || c.HasSound && !c.Muted && audible.Contains(index.Track.Id)))
            .Select(c => c.End).DefaultIfEmpty().Max();
        markers = sequence.Markers.OrderBy(m => m.Start).ToArray();
        chapters = markers.Where(m => m.Kind == MarkerKind.Chapter).ToArray();
    }

    public VideoTime Duration { get; }
    public TimelineSequence Sequence { get; }
    public BlackboardSnapshot Blackboard { get; }
    public bool HasDrivers { get; }

    public TimelineSample AtFrame(long frame, FrameRate rate) => At(VideoTime.FromFrames(frame, rate));

    public TimelineSample At(VideoTime time) => At(time, HasDrivers ? new PropertyFrame(Sequence, time) : null);

    public TimelineSample At(VideoTime time, PropertyFrame? properties)
    {
        if (!double.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }
        var tracks = new List<TrackSample>();
        foreach (var index in layers)
        {
            if (index.At(time, properties) is { } sample)
            {
                tracks.Add(sample);
            }
        }
        return new(time, tracks.ToArray(), ChapterAt(time)) { Properties = properties };
    }

    public ChapterSample? ChapterAt(VideoTime time)
    {
        var i = UpperBound(chapters, time, m => m.Start) - 1;
        ChapterSample? chapter = null;
        if (i >= 0)
        {
            VideoTime end = i + 1 < chapters.Length ? Math.Min(chapters[i + 1].Start, Duration) : Duration;
            if (end > time)
            {
                chapter = new(chapters[i], i, time - chapters[i].Start, end - chapters[i].Start);
            }
        }
        return chapter;
    }

    public TimelineMarker? Marker(Guid id) => Array.Find(markers, m => m.Id == id);

    internal static int UpperBound<T>(T[] items, VideoTime seconds, Func<T, VideoTime> key)
    {
        var a = 0;
        var b = items.Length;
        while (a < b)
        {
            var mid = a + (b - a) / 2;
            if (key(items[mid]) <= seconds)
            {
                a = mid + 1;
            }
            else
            {
                b = mid;
            }
        }
        return a;
    }

    public static ClipTransform TransformAt(ClipTransform source, AnimationCurve[] curves, VideoTime seconds)
    {
        if (curves.Length == 0)
        {
            return source;
        }
        double Value(string key, double fallback) => AnimationCurve.Sample(curves, key, seconds, fallback);
        Vector2 Pair(string key, Vector2 fallback, string x, string y)
        {
            foreach (var curve in curves)
            {
                if (curve.Property == key && curve.Keys.Length != 0 && curve.AppliesAt(seconds))
                {
                    return curve.EvaluateVector(seconds);
                }
            }
            return new(Value(x, fallback.X), Value(y, fallback.Y));
        }
        return source with
        {
            Position = Pair(nameof(source.Position), source.Position, nameof(source.X), nameof(source.Y)),
            Anchor = Pair(nameof(source.Anchor), source.Anchor, nameof(source.AnchorX), nameof(source.AnchorY)),
            Scale = Pair(nameof(source.Scale), source.Scale, nameof(source.ScaleX), nameof(source.ScaleY)),
            Rotation = Value(nameof(source.Rotation), source.Rotation),
            Opacity = Math.Clamp(Value(nameof(source.Opacity), source.Opacity), 0, 1)
        };
    }
}
