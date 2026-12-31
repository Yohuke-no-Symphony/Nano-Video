using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Uses the beat at the clip's in point as zero. Audio track offsets match the sampling offsets used for playback.</summary>
public sealed class BeatSource(Clip clip, BeatMap? beats, VideoTime audioOffset = default)
{
    private const double EPSILON = 1e-8;
    private readonly bool reliable = beats is { IsReliable: true } && double.IsFinite(audioOffset) &&
        clip.Speed > 0 && double.IsFinite(clip.Speed);

    public Clip Clip => clip;

    public double RelativeBeat(VideoTime time)
    {
        if (!reliable || time < clip.Start - EPSILON || time >= clip.End)
        {
            throw Uncovered();
        }
        return BeatAt(clip.SourceTime(time)) - BeatAt(clip.SourceIn);
    }

    public VideoTime TimeAt(double relativeBeat)
    {
        if (!reliable || !double.IsFinite(relativeBeat))
        {
            throw Uncovered();
        }
        var points = beats!.Points;
        var beat = relativeBeat + BeatAt(clip.SourceIn);
        if (beat < -EPSILON || beat > points.Length - 1 + EPSILON)
        {
            throw Uncovered();
        }
        beat = Math.Clamp(beat, 0, points.Length - 1);
        var left = Math.Min(points.Length - 2, (int)Math.Floor(beat));
        var seconds = points[left] + (points[left + 1] - points[left]) * (beat - left);
        var time = clip.Start + (seconds + audioOffset - clip.SourceIn) / clip.Speed;
        if (time < clip.Start - EPSILON || time >= clip.End)
        {
            throw Uncovered();
        }
        return time;
    }

    private double BeatAt(VideoTime source)
    {
        var seconds = source - audioOffset;
        var points = beats!.Points;
        if (seconds < points[0] - EPSILON || seconds > points[^1] + EPSILON)
        {
            throw Uncovered();
        }
        return beats.BeatAt(Math.Clamp(seconds, points[0], points[^1]));
    }

    private static InvalidOperationException Uncovered() => new(LanguageCatalog.Get("BeatFollowUncovered"));
}
