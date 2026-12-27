namespace VisualMusic.Media;

public sealed record AudioAnalysis(float[] Spectrum, float[] Waveform, float Energy)
{
    public float[] Envelope { get; init; } = [];

    public static AudioAnalysis Silence(int bands) => new(new float[bands], new float[bands], 0)
    {
        Envelope = new float[bands]
    };
}
