namespace NanoVideo.Core.Projects;

public sealed record FrameRate
{
    public FrameRate(int numerator, int denominator = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(numerator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator);

        Numerator = numerator;
        Denominator = denominator;
    }

    public int Numerator { get; }
    public int Denominator { get; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool SupportsDropFrame => DropFrameCount != 0;

    internal int DropFrameCount => Numerator * 1001L == Denominator * 30000L ? 2 :
        Numerator * 1001L == Denominator * 60000L ? 4 : 0;

    /// <summary>Counts output frames over a half-open selection, correcting final-frame rounding errors from subtracting nonzero start times.</summary>
    public long CountFrames(VideoTime start, VideoTime duration)
    {
        var end = (start + duration).TotalSeconds;
        var rounding = start > 0 ? Math.BitIncrement(end) - end : 0;
        var frames = (duration.TotalSeconds - rounding) * Numerator / Denominator;
        return Math.Max(1, checked((long)Math.Ceiling(Math.BitDecrement(frames))));
    }

    /// <summary>Returns the local frame index in the selection. The end position still displays the final frame.</summary>
    public long FrameAt(VideoTime seconds, VideoTime start, VideoTime duration)
    {
        var index = (long)Math.Floor(Math.BitIncrement(seconds.TotalSeconds * Numerator / Denominator));
        return Math.Clamp(index, 0, CountFrames(start, duration) - 1);
    }
}
