using System.Diagnostics;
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
    private readonly VideoDecodeWindow cpu = new(0);
    private VideoDecodeWindow? gpu;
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
    public long CachedBytes => (cpu.Cache.Count + (gpu?.Cache.Count ?? 0)) * (long)Width * Height * 4;
    internal long ConvertedFrames { get; private set; }
    internal long RandomSeeks { get; private set; }
    internal long SupersededReads { get; private set; }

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

    internal async Task<VideoFrameStorage> AcquireFrameAsync(VideoTime seconds, CancellationToken token,
        CancellationToken superseded = default, VideoReadTiming? timing = null) =>
        (await ReadFrameAsync(seconds, false, token, superseded, timing: timing).ConfigureAwait(false)).Current;

    internal async Task<VideoFrameStorage> AcquireGpuFrameAsync(double seconds, nint device, CancellationToken token,
        CancellationToken superseded = default, VideoReadTiming? timing = null) =>
        (await ReadFrameAsync(seconds, false, token, superseded, device: mode == HardwareMode.Cpu ? 0 : device, timing: timing)
            .ConfigureAwait(false)).Current;

    internal async Task<(VideoFrameStorage Current, VideoTime End)> AcquireGpuWindowAsync(VideoTime seconds,
        nint device, CancellationToken token, CancellationToken superseded = default, VideoFrameNeighborhood? neighbors = null,
        VideoReadTiming? timing = null)
    {
        var (frame, next) = await ReadFrameAsync(seconds, true, token, superseded, neighbors,
            device: mode == HardwareMode.Cpu ? 0 : device, timing: timing).ConfigureAwait(false);
        return (frame, next ?? DurationSeconds);
    }

    internal async Task<(VideoFrameStorage Current, VideoTime End)> AcquireWindowAsync(VideoTime seconds, CancellationToken token,
        CancellationToken superseded = default, VideoFrameNeighborhood? neighbors = null, VideoReadTiming? timing = null)
    {
        var (frame, next) = await ReadFrameAsync(seconds, true, token, superseded, neighbors, timing: timing).ConfigureAwait(false);
        return (frame, next ?? DurationSeconds);
    }

    internal async Task PrefetchAsync(VideoTime seconds, bool adjacent, CancellationToken token)
    {
        var (frame, _) = await ReadFrameAsync(seconds, adjacent, token, prefetchAdjacent: adjacent).ConfigureAwait(false);
        frame.Release();
    }

    internal VideoTime? NextScrubNeighbor(nint device, VideoFrameStorage current)
    {
        if (device == 0 || current.Texture == 0 || !OperatingSystem.IsMacOS() || !(info.FrameRate > 0) ||
            !gate.Wait(0))
        {
            return null;
        }
        try
        {
            // An interval hit may be far from the actual decoder cursor. Only advance the
            // pending image immediately after the current output, never a guessed VFR time.
            if (gpu is not { Ended: false, Decoder: { } decoder, TailEnd: { } next } || gpu.Device != device ||
                gpu.Cache.Last?.Value != current || next >= DurationSeconds)
            {
                return null;
            }
            // At the end of a GOP the next skip can discard this image. Reopening the GOP
            // for a nearby landing would decode its entire prefix again. Limit speculation
            // to a single interval within the decoder's short neighborhood of a keyframe.
            const int NEIGHBOR_FRAMES = 8;
            var span = NEIGHBOR_FRAMES / info.FrameRate;
            return decoder.HasKeyframeBetween(next, next + span) &&
                !decoder.HasKeyframeBetween(Math.Max(0, next - span), next) ? next : null;
        }
        finally
        {
            gate.Release();
        }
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

    private async Task<(VideoFrameStorage Current, VideoTime? Next)> ReadFrameAsync(VideoTime seconds, bool next,
        CancellationToken token, CancellationToken superseded = default, VideoFrameNeighborhood? neighbors = null,
        bool prefetchAdjacent = false, nint device = 0, VideoReadTiming? timing = null)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        if (!double.IsFinite(seconds) || seconds < 0 || seconds >= DurationSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        using var waiting = superseded.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(stop.Token, superseded) : null;
        var queued = timing is null ? 0 : Stopwatch.GetTimestamp();
        await gate.WaitAsync(waiting?.Token ?? stop.Token).ConfigureAwait(false);
        var window = cpu;
        try
        {
            if (timing is not null)
            {
                timing.GateMs = Stopwatch.GetElapsedTime(queued).TotalMilliseconds;
                timing.Path = "window";
            }
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            double? seek = null;
            if (device != 0)
            {
                if (gpu?.Device != device)
                {
                    gpu?.Dispose();
                    gpu = new(device);
                }
                window = gpu;
            }
            var upperBound = seconds + PTS_ROUNDING_SECONDS;
            var beyondTail = !window.TailEnd.HasValue || upperBound >= window.TailEnd.Value;
            // During a scrub, retained intervals can leave the decode cursor far behind the playhead.
            // Use a closer indexed keyframe on a miss. Open GOPs still take the normal PTS backoff below.
            var indexedSeek = device != 0 && neighbors is not null && !window.Ended &&
                window.TailEnd is { } tail && tail < seconds && window.Decoder?.HasKeyframeBetween(tail, seconds) == true;
            if (window.Cache.First is null || window.Cache.First.Value.Seconds > upperBound ||
                indexedSeek || !window.Ended && beyondTail && window.Cache.Last!.Value.Seconds + 2 < seconds)
            {
                seek = seconds;
                window.Decoder ??= new(path, info, Backend switch
                {
                    null => mode,
                    "CPU" => HardwareMode.Cpu,
                    _ => HardwareMode.Gpu
                }, device);
            }
            while (seek.HasValue || window.NeedsFrame(seconds, upperBound, next, prefetchAdjacent))
            {
                // Merge adjacent frames with equal PTS during prefetch too, so the cache never returns a zero-length frame.
                var (frame, skipped, end, hit) = await window.Decoder!.NextAsync(seek, upperBound, stop.Token, superseded, neighbors, timing)
                    .ConfigureAwait(false);
                if (frame is not null)
                {
                    ConvertedFrames++;
                }
                if (hit)
                {
                    // A retained frame does not advance the native cursor. Keep the forward window intact.
                    return (frame!, end);
                }
                if (seek.HasValue)
                {
                    if (seek > 0 || Backend is not null)
                    {
                        RandomSeeks++;
                    }
                    window.ClearCache();
                    window.Ended = false;
                }
                if (seek is > 0 && (frame == null || frame.Seconds > upperBound))
                {
                    if (frame is not null)
                    {
                        frame.Release();
                    }
                    seek = Math.Max(0, seek.Value - Math.Max(.25, 2 * (seconds - seek.Value)));
                    continue;
                }
                if (frame is null)
                {
                    window.Ended = true;
                    break;
                }
                Backend ??= window.Decoder.Backend;
                FallbackReason ??= window.Decoder.FallbackReason;
                seek = null;
                if (skipped)
                {
                    // Cache only contiguous presentation intervals. A frame before a skip cannot cover the skipped time.
                    window.ClearCache();
                }
                window.Ended = end == double.PositiveInfinity;
                window.TailEnd = window.Ended ? DurationSeconds : end;
                window.Cache.AddLast(frame);
                while (CachedBytes > budget)
                {
                    var other = window == cpu ? gpu : cpu;
                    if (other is { Cache.Count: > 1 } || other is { Cache.Count: 1 } && window.TailEnd is null)
                    {
                        other.EvictFirst();
                    }
                    else
                    {
                        window.EvictFirst();
                    }
                }
            }
            for (var node = window.Cache.Last; node != null; node = node.Previous)
            {
                if (node.Value.Seconds <= upperBound)
                {
                    return (node.Value.Retain(), node.Next?.Value.Seconds ?? window.TailEnd);
                }
            }
            var first = window.Cache.First?.Value ?? throw new InvalidDataException(LanguageCatalog.Get("MediaNoFrames"));
            return (first.Retain(), first.Seconds);
        }
        catch (OperationCanceledException) when (superseded.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            // A superseded native selection must seek again, but the decoder remains usable.
            SupersededReads++;
            window.ClearCache();
            window.Ended = false;
            throw;
        }
        catch
        {
            window.Dispose();
            stop.Token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            gate.Release();
        }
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
            cpu.Dispose();
            gpu?.Dispose();
            lifetime.Dispose();
        }
        finally
        {
            gate.Release();
        }
    }
}
