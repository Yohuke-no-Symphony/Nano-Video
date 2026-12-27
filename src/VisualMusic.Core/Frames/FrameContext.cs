using VisualMusic.Core.Projects;

namespace VisualMusic.Core.Frames;

public sealed record FrameContext(long FrameIndex, FrameRate FrameRate)
{
    public FrameScene Scene { get; init; } = new(-1, 0, "", 0, 0, .5f, .5f);
    public int CanvasWidth { get; init; }
    public int CanvasHeight { get; init; }

    public double TimeSeconds => FrameIndex * (double)FrameRate.Denominator / FrameRate.Numerator;

    public double EndSeconds => (FrameIndex + 1d) * FrameRate.Denominator / FrameRate.Numerator;

    public double RandomValue(int seed, int stream = 0)
    {
        var index = unchecked((int)(FrameIndex ^ (FrameIndex >> 32)));
        var key = unchecked((seed * 397 ^ index) * 397 ^ stream);
        return new Random(key).NextDouble();
    }

    public long SampleIndex(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        return checked((long)((Int128)FrameIndex * FrameRate.Denominator * sampleRate / FrameRate.Numerator));
    }
}
