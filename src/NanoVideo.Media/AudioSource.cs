using System.Runtime.InteropServices;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Mono analysis cache supporting concurrent random reads. Dispose it to close the file handle.</summary>
public sealed class AudioSource : IDisposable
{
    private readonly FileStream pcm;
    private readonly long sampleCount;

    internal AudioSource(FileStream pcm, string? contentHash = null)
    {
        this.pcm = pcm;
        ContentHash = contentHash;
        sampleCount = pcm.Length / sizeof(float);
    }

    public string? ContentHash { get; }
    public int SampleRate => AudioDecoder.SAMPLE_RATE;
    public VideoTime DurationSeconds => (double)sampleCount / SampleRate;

    public static async Task<AudioSource> LoadAsync(string path, CancellationToken token = default)
    {
        return new(await LoadPcmAsync(path, false, token).ConfigureAwait(false));
    }

    internal static async Task<FileStream> LoadPcmAsync(string path, bool stereo, CancellationToken token, MediaImportSettings? settings = null)
    {
        token.ThrowIfCancellationRequested();
        var temporary = Path.Combine(Path.GetTempPath(), $"NanoVideo-{Guid.NewGuid():N}.pcm");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.DeleteOnClose);
        try
        {
            await AudioImport.DecodeAsync(path, stream, stereo, AudioDecoder.SAMPLE_RATE, settings, token).ConfigureAwait(false);
            return stream;
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public AudioAnalysis Analyze(VideoTime seconds, int bands = 64)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bands);
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        if (seconds < 0 || seconds >= DurationSeconds)
        {
            return AudioAnalysis.Silence(bands);
        }

        Span<float> window = stackalloc float[AudioAnalyzer.WINDOW_SIZE];
        window.Clear();
        var first = (long)Math.Round(seconds * SampleRate) - window.Length / 2;
        var offset = (int)Math.Max(0, -first);
        var start = Math.Max(0, first);
        var count = (int)Math.Min(window.Length - offset, sampleCount - start);
        Read(start, window.Slice(offset, count));
        return AudioAnalyzer.Analyze(window, bands);
    }

    public float[] GetWaveform(int points, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(points);
        var peaks = new float[points];
        Span<float> buffer = stackalloc float[4096];
        for (long start = 0; start < sampleCount; start += buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            var block = buffer[..(int)Math.Min(buffer.Length, sampleCount - start)];
            Read(start, block);
            for (var i = 0; i < block.Length; i++)
            {
                var index = (int)((start + i) * (double)points / sampleCount);
                peaks[index] = Math.Max(peaks[index], Math.Abs(block[i]));
            }
        }
        return peaks;
    }

    public void Dispose()
    {
        pcm.Dispose();
    }

    private void Read(long start, Span<float> samples)
    {
        // Independent file offsets let preview seeks and frame-by-frame export read concurrently.
        var bytes = MemoryMarshal.AsBytes(samples);
        var offset = start * sizeof(float);
        while (!bytes.IsEmpty)
        {
            var count = RandomAccess.Read(pcm.SafeFileHandle, bytes, offset);
            if (count == 0)
            {
                throw new EndOfStreamException(LanguageCatalog.Get("MediaAnalysisCacheIncomplete"));
            }
            bytes = bytes[count..];
            offset += count;
        }
        foreach (ref var sample in samples)
        {
            sample = float.IsFinite(sample) ? Math.Clamp(sample, -1, 1) : 0;
        }
    }
}
