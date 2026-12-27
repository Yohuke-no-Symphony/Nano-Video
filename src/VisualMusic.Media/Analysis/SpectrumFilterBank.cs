using System.Numerics;

namespace VisualMusic.Media;

/// <summary>单个 Hann 窗及其对数三角滤波器组。构造后可供任意帧并发使用。</summary>
internal sealed class SpectrumFilterBank
{
    private readonly int[] reversed;
    private readonly double[] window;
    private readonly Complex[] roots;
    private readonly int[] starts;
    private readonly double[][] weights;

    internal SpectrumFilterBank(int sampleRate, int length, double[] centers)
    {
        var scale = (double)sampleRate / length;
        window = Enumerable.Range(0, length).Select(i => 0.5 - 0.5 * Math.Cos(Math.Tau * i / (length - 1))).ToArray();
        roots = Enumerable.Range(0, length / 2).Select(i => Complex.FromPolarCoordinates(1, -Math.Tau * i / length)).ToArray();
        reversed = new int[length];
        for (var i = 1; i < length; i++)
        {
            reversed[i] = (reversed[i >> 1] >> 1) | ((i & 1) * (length >> 1));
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

        // 独立积分得到低、中、高、全频能量，重叠的三角频带不能直接相加。
        (int Low, double High)[] ranges = [(30, 180), (180, 2200), (2200, 16000), (20, sampleRate / 2d)];
        for (var i = 0; i < ranges.Length; i++)
        {
            var first = (int)Math.Ceiling(ranges[i].Low / scale);
            var end = Math.Min(length / 2 + 1, (int)Math.Ceiling(ranges[i].High / scale));
            starts[centers.Length + i] = first;
            weights[centers.Length + i] = Enumerable.Repeat(norm, Math.Max(0, end - first)).ToArray();
        }
    }

    internal void Measure(ReadOnlySpan<float> stereo, Span<Complex> fft, Span<double> power, Span<double> bands)
    {
        var length = window.Length;
        var offset = stereo.Length / 2 - length;
        for (var i = 0; i < length; i++)
        {
            var index = offset + i * 2;
            fft[reversed[i]] = new Complex(stereo[index] * window[i], stereo[index + 1] * window[i]);
        }

        for (var size = 2; size <= length; size *= 2)
        {
            var half = size / 2;
            var step = length / size;
            for (var start = 0; start < length; start += size)
            {
                for (var i = 0; i < half; i++)
                {
                    var even = fft[start + i];
                    var odd = fft[start + i + half] * roots[i * step];
                    fft[start + i] = even + odd;
                    fft[start + i + half] = even - odd;
                }
            }
        }
        // 左声道作实部、右声道作虚部。正负频点的模平方之和为两路总功率的两倍。
        for (var bin = 0; bin <= length / 2; bin++)
        {
            var positive = fft[bin];
            var negative = fft[bin == 0 ? 0 : length - bin];
            power[bin] = (Squared(positive) + Squared(negative)) * 0.25;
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

    private static double Squared(Complex value) => value.Real * value.Real + value.Imaginary * value.Imaginary;
}
