using VisualMusic.Core.Projects;

namespace VisualMusic.Timeline;

public sealed class TimelineEngine
{
    private readonly TrackIndex[] layers;
    private readonly TimelineMarker[] chapters;
    private readonly TimelineMarker[] markers;

    public TimelineEngine(TimelineSequence sequence)
    {
        var audible = sequence.AudibleTracks().Select(t => t.Id).ToHashSet();
        var active = sequence.Tracks.Where(t => t.Kind is TrackKind.Midi or TrackKind.Audio ||
            sequence.Hierarchy(t).All(parent => parent.Visible)).ToArray();
        Duration = active.Where(t => t.Kind == TrackKind.Visual || audible.Contains(t.Id))
            .SelectMany(t => t.Clips.Where(c => t.Kind == TrackKind.Visual || !c.Muted))
            .Select(c => c.End).DefaultIfEmpty().Max();
        layers = active.Select(t => new TrackIndex(t)).ToArray();
        markers = sequence.Markers.OrderBy(m => m.Start).ToArray();
        chapters = markers.Where(m => m.Kind == MarkerKind.Chapter).ToArray();
    }

    public double Duration { get; }

    public TimelineSample AtFrame(long frame, FrameRate rate) => At(frame * (double)rate.Denominator / rate.Numerator);

    public TimelineSample At(double time)
    {
        if (!double.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }
        var tracks = new List<TrackSample>();
        foreach (var index in layers)
        {
            if (index.At(time) is { } sample)
            {
                tracks.Add(sample);
            }
        }
        var i = UpperBound(chapters, time, m => m.Start) - 1;
        ChapterSample? chapter = null;
        if (i >= 0)
        {
            var end = i + 1 < chapters.Length ? Math.Min(chapters[i + 1].Start, Duration) : Duration;
            if (end > time)
            {
                chapter = new(chapters[i], i, time - chapters[i].Start, end - chapters[i].Start);
            }
        }
        return new(time, tracks.ToArray(), chapter);
    }

    public TimelineMarker? Marker(Guid id) => Array.Find(markers, m => m.Id == id);

    internal static int UpperBound<T>(T[] items, double seconds, Func<T, double> key)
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

    public static ClipTransform TransformAt(ClipTransform source, AnimationCurve[] curves, double seconds)
    {
        if (curves.Length == 0)
        {
            return source;
        }
        double Value(string key, double fallback) => AnimationCurve.Sample(curves, key, seconds, fallback);
        return source with
        {
            X = Value(nameof(source.X), source.X),
            Y = Value(nameof(source.Y), source.Y),
            AnchorX = Value(nameof(source.AnchorX), source.AnchorX),
            AnchorY = Value(nameof(source.AnchorY), source.AnchorY),
            ScaleX = Value(nameof(source.ScaleX), source.ScaleX),
            ScaleY = Value(nameof(source.ScaleY), source.ScaleY),
            Rotation = Value(nameof(source.Rotation), source.Rotation),
            Opacity = Math.Clamp(Value(nameof(source.Opacity), source.Opacity), 0, 1)
        };
    }
}
