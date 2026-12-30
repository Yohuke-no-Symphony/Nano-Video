using NanoVideo.Localization;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

/// <summary>Generate combined stereo peaks across the full audio duration for thumbnails.</summary>
public static class AudioOverview
{
    public static Task<float[]> ReadPeaksAsync(string path, int columns, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        return Task.Run(() => ReadPeaks(path, columns, token), token);
    }

    private static float[] ReadPeaks(string path, int columns, CancellationToken token)
    {
        using var decoder = new NativeAudioDecoder(path, stereo: true);
        using var interrupt = token.Register(decoder.Cancel);
        decoder.Open(AudioDecoder.SAMPLE_RATE);
        var samples = new float[16384];
        // Container duration may be inaccurate. Merge adjacent peaks when full and retain at least twice the requested column resolution.
        var peaks = new float[checked(columns * 4)];
        var count = 0;
        long framesPerPeak = 1;
        long remaining = 0;
        long frames = 0;
        while (decoder.Read(samples) is > 0 and var length)
        {
            token.ThrowIfCancellationRequested();
            var offset = 0;
            while (offset < length)
            {
                if (remaining == 0)
                {
                    if (count == peaks.Length)
                    {
                        count /= 2;
                        for (var i = 0; i < count; i++)
                        {
                            peaks[i] = Math.Max(peaks[2 * i], peaks[2 * i + 1]);
                        }
                        framesPerPeak *= 2;
                    }
                    peaks[count++] = 0;
                    remaining = framesPerPeak;
                }
                var take = (int)Math.Min(remaining, (length - offset) / 2);
                var end = offset + take * 2;
                var peak = peaks[count - 1];
                for (; offset < end; offset++)
                {
                    var sample = Math.Abs(samples[offset]);
                    if (float.IsFinite(sample) && sample > peak)
                    {
                        peak = sample;
                    }
                }
                peaks[count - 1] = peak;
                remaining -= take;
                frames += take;
            }
        }
        token.ThrowIfCancellationRequested();
        if (frames == 0)
        {
            throw new InvalidDataException(LanguageCatalog.Format("MediaAudioNoSamples", path));
        }

        // Allocate columns by sample count and retain the last partial bucket.
        var result = new float[columns];
        var scale = (double)frames / framesPerPeak / columns;
        for (var x = 0; x < columns; x++)
        {
            var end = Math.Min(count, (int)Math.Ceiling((x + 1) * scale));
            for (var i = (int)(x * scale); i < end; i++)
            {
                result[x] = Math.Max(result[x], peaks[i]);
            }
        }
        return result;
    }
}
