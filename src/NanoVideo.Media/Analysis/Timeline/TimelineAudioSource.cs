using System.Runtime.InteropServices;
using NanoVideo.Localization;

namespace NanoVideo.Media;

/// <summary>Stereo source at 48 kHz. Block indices and local read positions use source sample frames.</summary>
public sealed class TimelineAudioSource : IDisposable
{
    public const int BLOCK_SAMPLES = TimelineAudioBlock.HOP * 1024;
    private const int FRAME_BYTES = 2 * sizeof(float);
    private readonly FileStream pcm;
    private readonly TimelineBlockCache cache;

    internal TimelineAudioSource(FileStream pcm, string directory)
    {
        this.pcm = pcm;
        SampleCount = pcm.Length / FRAME_BYTES;
        BlockCount = checked((int)((SampleCount - 1) / BLOCK_SAMPLES + 1));
        Key = AudioSourceCache.Identity(pcm);
        cache = new(directory, Key, SampleCount);
    }

    public string Key { get; }
    public long SampleCount { get; }
    public int BlockCount { get; }

    public bool HasBlock(int block, bool spectrum) => (uint)block < (uint)BlockCount && cache.Contains(block, spectrum);

    public Task<TimelineAudioBlock> ReadAsync(int block, bool spectrum, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(block);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(block, BlockCount);
        ObjectDisposedException.ThrowIf(pcm.SafeFileHandle.IsClosed, this);
        return Task.Run(() => cache.ReadAsync(this, block, spectrum, token), token);
    }

    /// <summary>Read interleaved stereo starting at the requested frame and pad outside the source with silence.</summary>
    public void ReadSamples(long first, Span<float> stereo)
    {
        if (stereo.Length % 2 != 0)
        {
            throw new ArgumentException(nameof(stereo));
        }
        var frames = stereo.Length / 2;
        if (first >= SampleCount || first <= -(long)frames)
        {
            stereo.Clear();
            return;
        }
        var start = Math.Max(0, first);
        var skip = (int)(start - first) * 2;
        var count = (int)Math.Min(frames - skip / 2, SampleCount - start) * 2;
        stereo[..skip].Clear();
        stereo[(skip + count)..].Clear();
        var samples = stereo.Slice(skip, count);
        var remaining = MemoryMarshal.AsBytes(samples);
        var offset = start * FRAME_BYTES;
        while (!remaining.IsEmpty)
        {
            var read = RandomAccess.Read(pcm.SafeFileHandle, remaining, offset);
            if (read == 0)
            {
                throw new EndOfStreamException(LanguageCatalog.Get("MediaStereoCacheIncomplete"));
            }
            remaining = remaining[read..];
            offset += read;
        }
        foreach (ref var sample in samples)
        {
            if (!float.IsFinite(sample))
            {
                sample = 0;
            }
        }
    }

    public void Dispose() => pcm.Dispose();
}
