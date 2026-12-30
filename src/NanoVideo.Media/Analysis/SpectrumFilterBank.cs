using System.Numerics;

namespace NanoVideo.Media;

/// <summary>A Hann window and logarithmic triangular filter bank, safe for concurrent frames after construction.</summary>
internal sealed class SpectrumFilterBank : IDisposable
{
    private readonly AccelerateFft? accelerated;
    private readonly int[] reversed = [];
    private readonly double[] window;
    private readonly Complex[] roots = [];
    private readonly int[] starts;
    private readonly double[][] weights;

    internal SpectrumFilterBank(int sampleRate, int length, double[] centers, bool allowAcceleration = true)
    {
        var scale = (double)sampleRate / length;
        window = Enumerable.Range(0, length).Select(i => 0.5 - 0.5 * Math.Cos(Math.Tau * i / (length - 1))).ToArray();
        accelerated = allowAcceleration ? AccelerateFft.TryCreate(length) : null;
        if (accelerated is null)
        {
            roots = Enumerable.Range(0, length / 2).Select(i => Complex.FromPolarCoordinates(1, -Math.Tau * i / length)).ToArray();
            reversed = new int[length];
            for (var i = 1; i < length; i++)
            {
                reversed[i] = (reversed[i >> 1] >> 1) | ((i & 1) * (length >> 1));
            }
        }

        var norm = 2 / (length * window.Sum(x => x * x));
        var step = centers[1] / centers[0] - 1;
        starts = new int[centers.Length + 4];
        weights = new double[starts.Length][];
        for (var band = 0; band < centers.Length; band++)
        {
            var center = centers[band];
            var width = Math.Max(scale, center * step);
            var first = Math.Max(0, (int)Math.Ceiling((center - width) / scale));
            var last = Math.Min(length / 2, (int)Math.Floor((center + width) / scale));
            starts[band] = first;
            weights[band] = Enumerable.Range(first, Math.Max(0, last - first + 1))
                .Select(bin => norm * Math.Max(0, 1 - Math.Abs(bin * scale - center) / width)).ToArray();
        }

        // Integrate bass, midrange, treble and broadband power separately because the triangular bands overlap.
        (int Low, double High)[] ranges = [(30, 180), (180, 2200), (2200, 16000), (20, sampleRate / 2d)];
        for (var i = 0; i < ranges.Length; i++)
        {
            var first = (int)Math.Ceiling(ranges[i].Low / scale);
            var end = Math.Min(length / 2 + 1, (int)Math.Ceiling(ranges[i].High / scale));
            starts[centers.Length + i] = first;
            weights[centers.Length + i] = Enumerable.Repeat(norm, Math.Max(0, end - first)).ToArray();
        }
    }

    internal void Measure(ReadOnlySpan<float> stereo, double[] real, double[] imaginary, Span<double> power,
        Span<double> bands)
    {
        var length = window.Length;
        var offset = stereo.Length / 2 - length;
        for (var i = 0; i < length; i++)
        {
            var index = offset + i * 2;
            var target = accelerated is null ? reversed[i] : i;
            real[target] = stereo[index] * window[i];
            imaginary[target] = stereo[index + 1] * window[i];
        }
        if (accelerated is not null)
        {
            accelerated.Transform(real, imaginary);
        }
        else
        {
            Transform(real, imaginary);
        }
        // Pack left and right into the real and imaginary parts. The squared magnitudes of both frequency signs sum to twice the total stereo power.
        for (var bin = 0; bin <= length / 2; bin++)
        {
            var mirror = bin == 0 ? 0 : length - bin;
            var positive = real[bin] * real[bin] + imaginary[bin] * imaginary[bin];
            var negative = real[mirror] * real[mirror] + imaginary[mirror] * imaginary[mirror];
            power[bin] = (positive + negative) * 0.25;
        }

        for (var band = 0; band < weights.Length; band++)
        {
            var first = starts[band];
            var filter = weights[band];
            var sum = 0d;
            for (var i = 0; i < filter.Length; i++)
            {
                sum += power[first + i] * filter[i];
            }
            bands[band] = sum;
        }
    }

    private void Transform(double[] real, double[] imaginary)
    {
        var length = window.Length;
        for (var size = 2; size <= length; size *= 2)
        {
            var half = size / 2;
            var step = length / size;
            for (var start = 0; start < length; start += size)
            {
                for (var i = 0; i < half; i++)
                {
                    var even = start + i;
                    var odd = even + half;
                    var factor = roots[i * step];
                    var x = real[odd] * factor.Real - imaginary[odd] * factor.Imaginary;
                    var y = real[odd] * factor.Imaginary + imaginary[odd] * factor.Real;
                    real[odd] = real[even] - x;
                    imaginary[odd] = imaginary[even] - y;
                    real[even] += x;
                    imaginary[even] += y;
                }
            }
        }
    }

    /// <summary>Release the native transform plan for this window.</summary>
    public void Dispose() => accelerated?.Dispose();
}
