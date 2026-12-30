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

    /// <summary>计算左闭右开选段的输出帧数，消除非零起点相减产生的尾帧舍入误差。</summary>
    public long CountFrames(double start, double duration)
    {
        var end = start + duration;
        var rounding = start > 0 ? Math.BitIncrement(end) - end : 0;
        var frames = (duration - rounding) * Numerator / Denominator;
        return Math.Max(1, checked((long)Math.Ceiling(Math.BitDecrement(frames))));
    }

    /// <summary>返回选段内的本地帧号，停在终点时仍显示最后一帧。</summary>
    public long FrameAt(double seconds, double start, double duration)
    {
        var index = (long)Math.Floor(Math.BitIncrement(seconds * Numerator / Denominator));
        return Math.Clamp(index, 0, CountFrames(start, duration) - 1);
    }
}
