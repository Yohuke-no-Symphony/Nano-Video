using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Seek by source time. Keep the decoder for sequential playback and restart at a keyframe for backward or long seeks.</summary>
public sealed class VideoSource : IDisposable
{
    private const long DEFAULT_CACHE_BYTES = 64 * 1024 * 1024;
    internal const int WINDOW_FRAMES = 2;
    internal const double PTS_ROUNDING_SECONDS = 1e-10;
    private readonly string path;
    private readonly MediaInfo info;
    private readonly long budget;
    private readonly HardwareMode mode;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly LinkedList<VideoFrameStorage> cache = [];
    private VideoDecoder? decoder;
    private bool ended;
    private int disposed;

    private VideoSource(string path, MediaInfo info, long cacheBytes, HardwareMode mode)
    {
        this.path = path;
        this.info = info;
        this.mode = mode;
        budget = Math.Max(cacheBytes, checked(info.Width * info.Height * 4L * WINDOW_FRAMES));
    }

    public string? Backend { get; private set; }
    public string? FallbackReason { get; private set; }
    public int Width => info.Width;
    public MediaInfo Info => info;
    public int Height => info.Height;
    public bool HasAudio => info.HasAudio;
    public VideoTime DurationSeconds => info.DurationSeconds;
    public long CachedBytes => cache.Count * (long)Width * Height * 4;

    /// <summary>Probe the video and budget the cache in bytes. Keep at least two adjacent frames to determine the presentation interval.</summary>
    public static async Task<VideoSource> OpenAsync(string path, CancellationToken token = default,
        long cacheBytes = DEFAULT_CACHE_BYTES, HardwareMode mode = HardwareMode.Auto)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cacheBytes);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        var absolute = Path.GetFullPath(path);
        var info = await MediaProbe.ReadAsync(absolute, token).ConfigureAwait(false);
        if (!info.HasVideo || info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > Array.MaxLength / 4)
        {
            throw new InvalidDataException(LanguageCatalog.Get("MediaNoVideo"));
        }
        return new(absolute, info, cacheBytes, mode);
    }

    /// <summary>Find the frame by presentation time. Allow subnanosecond rounding when subtracting clip start and keep the upper bound exclusive.</summary>
    public async Task<VideoFrame> GetFrameAsync(VideoTime seconds, CancellationToken token = default) =>
        (await AcquireFrameAsync(seconds, token).ConfigureAwait(false)).Publish();

    internal async Task<VideoFrameStorage> AcquireFrameAsync(VideoTime seconds, CancellationToken token) =>
        (await ReadFrameAsync(seconds, false, token).ConfigureAwait(false)).Current;

    internal async Task<(VideoFrameStorage Current, VideoTime End)> AcquireWindowAsync(VideoTime seconds, CancellationToken token)
    {
        var (frame, next) = await ReadFrameAsync(seconds, true, token).ConfigureAwait(false);
        return (frame, next ?? DurationSeconds);
    }

    internal async Task PrefetchAsync(VideoTime seconds, bool adjacent, CancellationToken token)
    {
        var (frame, _) = await ReadFrameAsync(seconds, adjacent, token).ConfigureAwait(false);
        frame.Release();
    }

    /// <summary>Read the frame and next PTS so preview proxies can reuse the actual presentation interval.</summary>
    public async Task<VideoFrameWindow> GetFrameWindowAsync(VideoTime seconds, CancellationToken token = default)
    {
        var (current, end) = await AcquireWindowAsync(seconds, token).ConfigureAwait(false);
        return new(current.Publish(), end);
    }

    /// <summary>Step between adjacent presentation timestamps for variable frame rates. The last frame ends at source end.</summary>
    public async Task<VideoTime> StepAsync(VideoTime seconds, int direction, CancellationToken token = default)
    {
        if (direction is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }
        if (seconds == DurationSeconds)
        {
            var last = await GetFrameAsync(Math.BitDecrement(seconds), token).ConfigureAwait(false);
            return direction < 0 ? last.Seconds : seconds;
        }
        if (direction > 0)
        {
            var window = await GetFrameWindowAsync(seconds, token).ConfigureAwait(false);
            return window.EndSeconds;
        }
        var current = await GetFrameAsync(seconds, token).ConfigureAwait(false);
        if (current.Seconds <= 0)
        {
            return 0;
        }
        var previous = await GetFrameAsync(Math.Max(0, current.Seconds - 2 * PTS_ROUNDING_SECONDS), token)
            .ConfigureAwait(false);
        return previous.Seconds;
    }

    private async Task<(VideoFrameStorage Current, VideoTime? Next)> ReadFrameAsync(VideoTime seconds, bool next, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        if (!double.IsFinite(seconds) || seconds < 0 || seconds >= DurationSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        await gate.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            double? seek = null;
            var upperBound = seconds + PTS_ROUNDING_SECONDS;
            if (cache.First is null || cache.First.Value.Seconds > upperBound ||
                !ended && cache.Last!.Value.Seconds + 2 < seconds)
            {
                ClearCache();
                ended = false;
                seek = seconds;
                decoder ??= new(path, info, Backend switch
                {
                    null => mode,
                    "CPU" => HardwareMode.Cpu,
                    _ => HardwareMode.Gpu
                });
            }
            while (!ended && (cache.Last is null || (next
                ? cache.Last.Value.Seconds <= upperBound
                : cache.Last.Value.Seconds < seconds - PTS_ROUNDING_SECONDS)))
            {
                // Merge adjacent frames with equal PTS during prefetch too, so the cache never returns a zero-length frame.
                var (frame, skipped) = await decoder!.NextAsync(seek, upperBound, stop.Token).ConfigureAwait(false);
                if (seek is > 0 && (frame == null || frame.Seconds > upperBound))
                {
                    seek = Math.Max(0, seek.Value - Math.Max(.25, 2 * (seconds - seek.Value)));
                    continue;
                }
                if (frame is null)
                {
                    ended = true;
                    break;
                }
                Backend ??= decoder.Backend;
                FallbackReason ??= decoder.FallbackReason;
                seek = null;
                if (skipped)
                {
                    // Cache only contiguous presentation intervals. A frame before a skip cannot cover the skipped time.
                    ClearCache();
                }
                cache.AddLast(new VideoFrameStorage(frame, decoder!.Recycle));
                while (CachedBytes > budget)
                {
                    cache.First!.Value.Release();
                    cache.RemoveFirst();
                }
            }
            for (var node = cache.Last; node != null; node = node.Previous)
            {
                if (node.Value.Seconds <= upperBound)
                {
                    return (node.Value.Retain(), node.Next?.Value.Seconds);
                }
            }
            var first = cache.First?.Value ?? throw new InvalidDataException(LanguageCatalog.Get("MediaNoFrames"));
            return (first.Retain(), first.Seconds);
        }
        catch
        {
            Reset();
            stop.Token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    private void ClearCache()
    {
        foreach (var frame in cache)
        {
            frame.Release();
        }
        cache.Clear();
    }

    private void Reset()
    {
        ClearCache();
        decoder?.Dispose();
        decoder = null;
        ended = false;
    }

    /// <summary>Cancel pending work, close the native decoder and release cached frames.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }
        lifetime.Cancel();
        gate.Wait();
        try
        {
            Reset();
            lifetime.Dispose();
        }
        finally
        {
            gate.Release();
        }
    }
}
