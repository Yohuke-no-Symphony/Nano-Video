using NanoVideo.Media;

namespace NanoVideo.Desktop.Timeline;

// Anchor tiles to the source sample grid so moving, retiming and panning can reuse them.
internal readonly record struct TimelineTileKey(long Start, long Step, bool Spectrum)
{
    public int Width => (int)Math.Clamp(4 * TimelineAudioSource.BLOCK_SAMPLES / Step, 1, 256);
    public long Length => Step * Width;

    public static TimelineTileKey At(long sample, double samplesPerPixel, bool spectrum)
    {
        var minimum = spectrum ? TimelineAudioBlock.HOP : 1;
        var step = Math.Max(minimum, 1L << Math.Clamp(Math.ILogB(samplesPerPixel), 0, 50));
        var key = new TimelineTileKey(0, step, spectrum);
        return key with { Start = sample / key.Length * key.Length };
    }
}
