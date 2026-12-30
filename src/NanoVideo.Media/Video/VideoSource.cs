using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>按源文件时间定位画面。顺播保留解码器，回跳或长距离跳转时从关键帧重新解码。</summary>
public sealed class VideoSource : IDisposable
{
    private const long DEFAULT_CACHE_BYTES = 64 * 1024 * 1024;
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
        budget = Math.Max(cacheBytes, checked(info.Width * info.Height * 4L * 2));
    }

    public string? Backend { get; private set; }
    public string? FallbackReason { get; private set; }
    public int Width => info.Width;
    public MediaInfo Info => info;
    public int Height => info.Height;
    public bool HasAudio => info.HasAudio;
    public double DurationSeconds => info.DurationSeconds;
    public long CachedBytes => cache.Count * (long)Width * Height * 4;

    /// <summary>探测视频，按给定字节数分配缓存预算，至少保留相邻两帧以判定显示区间。</summary>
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

    /// <summary>按显示时间戳取帧。允许时间线减去片段起点产生的亚纳秒舍入误差，区间仍为左闭右开。</summary>
    public async Task<VideoFrame> GetFrameAsync(double seconds, CancellationToken token = default) =>
        (await AcquireFrameAsync(seconds, token).ConfigureAwait(false)).Publish();

    internal async Task<VideoFrameStorage> AcquireFrameAsync(double seconds, CancellationToken token) =>
        (await ReadFrameAsync(seconds, false, token).ConfigureAwait(false)).Current;

    internal async Task<(VideoFrameStorage Current, double End)> AcquireWindowAsync(double seconds, CancellationToken token)
    {
        var (frame, next) = await ReadFrameAsync(seconds, true, token).ConfigureAwait(false);
        return (frame, next ?? DurationSeconds);
    }

    internal async Task PrefetchAsync(double seconds, bool adjacent, CancellationToken token)
    {
        var (frame, _) = await ReadFrameAsync(seconds, adjacent, token).ConfigureAwait(false);
        frame.Release();
    }

    /// <summary>读取当前帧以及下一显示时间戳，供预览代理按源帧真实区间复用。</summary>
    public async Task<VideoFrameWindow> GetFrameWindowAsync(double seconds, CancellationToken token = default)
    {
        var (current, end) = await AcquireWindowAsync(seconds, token).ConfigureAwait(false);
        return new(current.Publish(), end);
    }

    /// <summary>按相邻显示时间戳步进，适用于可变帧率。最后一帧的下一个边界为源结束时间。</summary>
    public async Task<double> StepAsync(double seconds, int direction, CancellationToken token = default)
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

    private async Task<(VideoFrameStorage Current, double? Next)> ReadFrameAsync(double seconds, bool next, CancellationToken token)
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
                // 预读相邻显示区间也要合并相同 PTS 的图像，避免缓存命中零时长的帧。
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
                    // 缓存只表示连续的显示区间，不能让跳帧前的旧画面覆盖中间被略过的时间。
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

    /// <summary>取消在途请求，关闭原生解码会话并释放帧缓存。</summary>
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
