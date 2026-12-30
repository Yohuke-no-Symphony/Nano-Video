using System.Numerics;
using System.Runtime.InteropServices;

namespace NanoVideo.Media;

/// <summary>Immutable block on the source sample grid. Reduce groups of four columns to extrema until one column remains.</summary>
public sealed class TimelineAudioBlock
{
    public const int HOP = 256;
    public const int BINS = 256;
    internal const int FACTOR = 4;
    private const int WAVE_BYTES = 2 * sizeof(float);
    private readonly byte[] data;
    private readonly int[] offsets;

    internal TimelineAudioBlock(long firstSample, int sampleCount, bool spectrum, bool built)
    {
        FirstSample = firstSample;
        SampleCount = sampleCount;
        IsSpectrum = spectrum;
        WasBuilt = built;
        var columns = (sampleCount + HOP - 1) / HOP;
        var starts = new List<int>();
        var total = 0;
        while (true)
        {
            starts.Add(total);
            total += columns * (spectrum ? BINS : WAVE_BYTES);
            if (columns == 1)
            {
                break;
            }
            columns = (columns + FACTOR - 1) / FACTOR;
        }
        offsets = starts.ToArray();
        data = new byte[total];
    }

    public long FirstSample { get; }
    public int SampleCount { get; }
    public bool IsSpectrum { get; }
    public bool WasBuilt { get; }
    public long ByteSize => data.LongLength;
    internal Span<byte> Data => data;
    internal ReadOnlySpan<int> Offsets => offsets;

    public static double Frequency(int bin)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bin);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(bin, BINS);
        return 20 * Math.Pow(1000, bin / (BINS - 1d));
    }

    /// <summary>Read row peaks over source samples [first, end), ordered by increasing frequency. Values 0–255 represent −96 to 0 dB.</summary>
    public void Accumulate(long first, long end, Span<byte> maxima)
    {
        if (!IsSpectrum || maxima.Length != BINS)
        {
            throw new ArgumentException(nameof(maxima));
        }
        var (start, finish) = Columns(first, end);
        while (start < finish)
        {
            var offset = Next(ref start, finish, BINS);
            Merge(data.AsSpan(offset, BINS), maxima);
        }
    }

    /// <summary>Combine stereo extrema from base columns intersecting [first, end). Use source samples for exact edges.</summary>
    public void Accumulate(long first, long end, ref float minimum, ref float maximum)
    {
        if (IsSpectrum)
        {
            throw new InvalidOperationException();
        }
        var (start, finish) = Columns(first, end);
        while (start < finish)
        {
            var offset = Next(ref start, finish, WAVE_BYTES);
            var pair = MemoryMarshal.Cast<byte, float>(data.AsSpan(offset, WAVE_BYTES));
            minimum = Math.Min(minimum, pair[0]);
            maximum = Math.Max(maximum, pair[1]);
        }
    }

    private (int Start, int End) Columns(long first, long end)
    {
        var start = Math.Max(first, FirstSample);
        var finish = Math.Min(end, FirstSample + SampleCount);
        if (finish <= start)
        {
            return (0, 0);
        }
        return ((int)(start - FirstSample) / HOP, ((int)(finish - FirstSample) + HOP - 1) / HOP);
    }

    // Use parent columns only when fully covered. Descend to base columns at both edges.
    private int Next(ref int index, int end, int stride)
    {
        var level = 0;
        var width = 1;
        while (level + 1 < offsets.Length && index % (width * FACTOR) == 0 && index + width * FACTOR <= end)
        {
            width *= FACTOR;
            level++;
        }
        var offset = offsets[level] + index / width * stride;
        index += width;
        return offset;
    }

    internal void BuildLevels()
    {
        var stride = IsSpectrum ? BINS : WAVE_BYTES;
        for (var level = 1; level < offsets.Length; level++)
        {
            var parent = offsets[level];
            var last = parent;
            for (var index = offsets[level - 1]; index < last; index += FACTOR * stride)
            {
                var children = data.AsSpan(index, Math.Min(last - index, FACTOR * stride));
                var result = data.AsSpan(parent, stride);
                if (IsSpectrum)
                {
                    for (var i = 0; i < children.Length; i += stride)
                    {
                        Merge(children.Slice(i, stride), result);
                    }
                }
                else
                {
                    Extrema(MemoryMarshal.Cast<byte, float>(children), MemoryMarshal.Cast<byte, float>(result));
                }
                parent += stride;
            }
        }
    }

    internal static void Extrema(ReadOnlySpan<float> frames, Span<float> result)
    {
        var minimum = frames[0];
        var maximum = frames[0];
        foreach (var value in frames)
        {
            minimum = Math.Min(minimum, value);
            maximum = Math.Max(maximum, value);
        }
        result[0] = minimum;
        result[1] = maximum;
    }

    private static void Merge(ReadOnlySpan<byte> source, Span<byte> target)
    {
        var input = MemoryMarshal.Cast<byte, Vector<byte>>(source);
        var output = MemoryMarshal.Cast<byte, Vector<byte>>(target);
        for (var i = 0; i < input.Length; i++)
        {
            output[i] = Vector.Max(input[i], output[i]);
        }
    }
}
