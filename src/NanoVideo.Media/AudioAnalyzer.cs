using System.Numerics;

namespace NanoVideo.Media;

internal static class AudioAnalyzer
{
    internal const int WINDOW_SIZE = 2048;
    private static readonly Complex[] roots = Enumerable.Range(0, WINDOW_SIZE / 2)
        .Select(i => Complex.FromPolarCoordinates(1, -Math.Tau * i / WINDOW_SIZE)).ToArray();
    private static readonly double[] hann = Enumerable.Range(0, WINDOW_SIZE)
        .Select(i => 0.5 - 0.5 * Math.Cos(Math.Tau * i / WINDOW_SIZE)).ToArray();

    internal static AudioAnalysis Analyze(ReadOnlySpan<float> samples, int bands)
    {
        var waveform = new float[bands];
        var envelope = new float[bands];
        var spectrum = new float[bands];
        var sum = 0d;
        Span<Complex> bins = stackalloc Complex[WINDOW_SIZE];
        for (var i = 0; i < samples.Length; i++)
        {
            var value = samples[i];
            sum += value * value;
            bins[i] = value * hann[i];
        }
        Transform(bins);
        for (var i = 0; i < bands; i++)
        {
            var start = (int)((long)i * WINDOW_SIZE / bands);
            var end = Math.Max(start + 1, (int)((long)(i + 1) * WINDOW_SIZE / bands));
            waveform[i] = samples[(start + end) / 2];
            for (var j = start; j < end; j++)
            {
                envelope[i] = Math.Max(envelope[i], Math.Abs(samples[j]));
            }

            // Space bands logarithmically from the first non-DC bin to Nyquist and correct peaks for Hann coherent gain.
            var low = Math.Max(1, (int)Math.Pow(WINDOW_SIZE / 2, (double)i / bands));
            var high = Math.Max(low + 1, (int)Math.Pow(WINDOW_SIZE / 2, (double)(i + 1) / bands));
            for (var bin = low; bin < high; bin++)
            {
                spectrum[i] = Math.Max(spectrum[i], Math.Min(1, (float)(bins[bin].Magnitude * 4 / WINDOW_SIZE)));
            }
        }
        return new(spectrum, waveform, (float)Math.Sqrt(sum / WINDOW_SIZE)) { Envelope = envelope };
    }

    private static void Transform(Span<Complex> bins)
    {
        var reversed = 0;
        for (var i = 1; i < bins.Length; i++)
        {
            var bit = bins.Length / 2;
            while ((reversed & bit) != 0)
            {
                reversed ^= bit;
                bit >>= 1;
            }
            reversed ^= bit;
            if (i < reversed)
            {
                (bins[i], bins[reversed]) = (bins[reversed], bins[i]);
            }
        }
        for (var size = 2; size <= bins.Length; size *= 2)
        {
            var half = size / 2;
            for (var start = 0; start < bins.Length; start += size)
            {
                for (var i = 0; i < half; i++)
                {
                    var even = bins[start + i];
                    var odd = bins[start + i + half] * roots[i * (bins.Length / size)];
                    bins[start + i] = even + odd;
                    bins[start + i + half] = even - odd;
                }
            }
        }
    }
}
