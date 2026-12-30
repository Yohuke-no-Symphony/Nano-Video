using System.Runtime.InteropServices;

namespace NanoVideo.Media;

/// <summary>Align each column to the same source sample, blend three windows in the power domain and use a fixed brightness reference across sources.</summary>
internal sealed class TimelineAudioAnalyzer(bool allowAcceleration) : IDisposable
{
    private const int LOW = 8192;
    private const int MID = 2048;
    private const int HIGH = 1024;
    private const int STRIDE = TimelineAudioBlock.BINS + 4;
    private const int HOP = TimelineAudioBlock.HOP;
    private static readonly double[] frequencies = Enumerable.Range(0, TimelineAudioBlock.BINS)
        .Select(TimelineAudioBlock.Frequency).ToArray();
    private static readonly double[] midBlend = frequencies.Select(value => Blend(value, 500)).ToArray();
    private static readonly double[] highBlend = frequencies.Select(value => Blend(value, 3000)).ToArray();

    private readonly SpectrumFilterBank low = new(AudioDecoder.SAMPLE_RATE, LOW, frequencies, allowAcceleration);
    private readonly SpectrumFilterBank mid = new(AudioDecoder.SAMPLE_RATE, MID, frequencies, allowAcceleration);
    private readonly SpectrumFilterBank high = new(AudioDecoder.SAMPLE_RATE, HIGH, frequencies, allowAcceleration);
    private readonly double[] real = new double[LOW];
    private readonly double[] imaginary = new double[LOW];
    private readonly double[] power = new double[LOW / 2 + 1];

    internal static void Build(TimelineAudioSource source, TimelineAudioBlock block, CancellationToken token,
        bool allowAcceleration = true)
    {
        var padding = block.IsSpectrum ? LOW / 2 : 0;
        var samples = new float[(block.SampleCount + 2 * padding) * 2];
        source.ReadSamples(block.FirstSample - padding, samples);
        token.ThrowIfCancellationRequested();
        if (samples.AsSpan().ContainsAnyExcept(0f))
        {
            if (block.IsSpectrum)
            {
                using var analyzer = new TimelineAudioAnalyzer(allowAcceleration);
                analyzer.Analyze(block, samples, token);
            }
            else
            {
                var pairs = MemoryMarshal.Cast<byte, float>(block.Data);
                for (var i = 0; i < block.SampleCount; i += HOP)
                {
                    var length = Math.Min(HOP, block.SampleCount - i);
                    TimelineAudioBlock.Extrema(samples.AsSpan(2 * i, 2 * length), pairs.Slice(2 * (i / HOP), 2));
                }
            }
            block.BuildLevels();
        }
    }

    private void Analyze(TimelineAudioBlock block, ReadOnlySpan<float> samples, CancellationToken token)
    {
        Span<double> bass = stackalloc double[STRIDE];
        Span<double> middle = stackalloc double[STRIDE];
        Span<double> treble = stackalloc double[STRIDE];
        for (var index = 0; index < block.SampleCount; index += HOP)
        {
            token.ThrowIfCancellationRequested();
            var frame = samples.Slice(index * 2, LOW * 2);
            if (!frame.ContainsAnyExcept(0f))
            {
                continue;
            }
            low.Measure(frame, real, imaginary, power, bass);
            mid.Measure(frame.Slice(LOW - MID, MID * 2), real, imaginary, power, middle);
            high.Measure(frame.Slice(LOW - HIGH, HIGH * 2), real, imaginary, power, treble);
            var column = block.Data.Slice(index / HOP * TimelineAudioBlock.BINS, TimelineAudioBlock.BINS);
            for (var row = 0; row < column.Length; row++)
            {
                var lower = double.Lerp(bass[row], middle[row], midBlend[row]);
                var value = double.Lerp(lower, treble[row], highBlend[row]);
                // A full-scale sine has mean power 0.5. Each filter bank already compensates for Hann window energy.
                var db = 10 * Math.Log10(Math.Max(value * 2, 1e-10));
                column[row] = (byte)Math.Clamp(Math.Round((db + 96) * (255d / 96)), 0, 255);
            }
        }
    }

    private static double Blend(double frequency, double crossover) =>
        Math.Clamp(Math.Log2(frequency / crossover) + 0.5, 0, 1);

    public void Dispose()
    {
        low.Dispose();
        mid.Dispose();
        high.Dispose();
    }
}
