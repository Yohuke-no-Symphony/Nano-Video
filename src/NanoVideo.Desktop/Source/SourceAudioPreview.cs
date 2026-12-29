namespace NanoVideo.Desktop.Source;

internal sealed record SourceAudioPreview(float[] Minimum, float[] Maximum, byte[] Spectrum)
{
    public long FirstSample { get; init; }
    public float[] Stereo { get; init; } = [];
}
