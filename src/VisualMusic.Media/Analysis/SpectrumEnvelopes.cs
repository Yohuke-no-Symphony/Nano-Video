using VisualMusic.Core.Projects;
using static VisualMusic.Media.DualWindowSpectrum;

namespace VisualMusic.Media;

internal static class SpectrumEnvelopes
{
    internal static void Normalize(float[] table, FrameRate rate, ParallelOptions options)
    {
        var reference = new double[STRIDE];
        var frames = table.Length / STRIDE;
        var percentile = (frames - 1) * 0.996;
        var lower = (int)percentile;
        var upper = (int)Math.Ceiling(percentile);
        var token = options.CancellationToken;
        Parallel.For(0, STRIDE, options, () => new float[frames], (band, _, samples) =>
        {
            token.ThrowIfCancellationRequested();
            for (var frame = 0; frame < samples.Length; frame++)
            {
                samples[frame] = table[frame * STRIDE + band];
            }
            Array.Sort(samples);
            reference[band] = samples[lower] + (samples[upper] - samples[lower]) * (percentile - lower);
            return samples;
        }, _ => { });
        Blur(reference.AsSpan(0, BANDS), Kernel(3));
        var smoothing = Kernel(0.6);
        var attack = 1 - Math.Pow(0.18, 30d * rate.Denominator / rate.Numerator);
        var release = 1 - Math.Pow(0.69, 30d * rate.Denominator / rate.Numerator);
        var previous = new double[STRIDE];
        Span<double> values = stackalloc double[STRIDE];
        ReadOnlySpan<double> dynamicRange = [27, 27, 28, 26];
        for (var start = 0; start < table.Length; start += STRIDE)
        {
            token.ThrowIfCancellationRequested();
            var silent = table[start + STRIDE - 1] < -85;
            for (var i = 0; i < STRIDE; i++)
            {
                var width = i < BANDS ? 36 : dynamicRange[i - BANDS];
                var decibels = table[start + i] - reference[i] - 1;
                values[i] = Math.Pow(Math.Clamp(1 + decibels / width, 0, 1), 1.55);
            }
            Blur(values[..BANDS], smoothing);
            for (var i = 0; i < STRIDE; i++)
            {
                var change = values[i] - previous[i];
                previous[i] += change * (change > 0 ? attack : release);
                table[start + i] = silent ? 0 : (float)previous[i];
            }
        }
    }

    private static double[] Kernel(double sigma)
    {
        var radius = (int)Math.Round(4 * sigma);
        var weights = Enumerable.Range(-radius, radius * 2 + 1)
            .Select(i => Math.Exp(-i * i / (2 * sigma * sigma))).ToArray();
        var total = weights.Sum();
        return weights.Select(weight => weight / total).ToArray();
    }

    private static void Blur(Span<double> values, double[] kernel)
    {
        Span<double> source = stackalloc double[BANDS];
        values.CopyTo(source);
        var radius = kernel.Length / 2;
        for (var i = 0; i < values.Length; i++)
        {
            var sum = 0d;
            for (var j = 0; j < kernel.Length; j++)
            {
                var x = i + j - radius;
                if (x < 0)
                {
                    x = -x - 1;
                }
                else if (x >= values.Length)
                {
                    x = 2 * values.Length - 1 - x;
                }
                sum += source[x] * kernel[j];
            }
            values[i] = sum;
        }
    }
}
