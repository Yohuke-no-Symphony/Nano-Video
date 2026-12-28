namespace VisualMusic.Media;

/// <summary>按源文件时间定位画面。顺播保留解码器，回跳或长距离跳转时从关键帧重新解码。</summary>
public sealed class VideoSource : IDisposable
{
    private const long DEFAULT_CACHE_BYTES = 64 * 1024 * 1024;
    private readonly string path;
    private readonly MediaInfo info;
    private readonly long budget;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly LinkedList<VideoFrame> cache = [];
    private VideoDecoder? decoder;
    private bool ended;
    private int disposed;

    private VideoSource(string path, MediaInfo info, long cacheBytes)
    {
        this.path = path;
        this.info = info;
        budget = Math.Max(cacheBytes, checked(info.Width * info.Height * 4L * 2));
    }

    public int Width => info.Width;
    public int Height => info.Height;
    public bool HasAudio => info.HasAudio;
    public double DurationSeconds => info.DurationSeconds;
    public long CachedBytes => cache.Count * (long)Width * Height * 4;

    /// <summary>探测视频，按给定字节数分配缓存预算，至少保留相邻两帧以判定显示区间。</summary>
    public static async Task<VideoSource> OpenAsync(string path, CancellationToken token = default,
        long cacheBytes = DEFAULT_CACHE_BYTES)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cacheBytes);
        var absolute = Path.GetFullPath(path);
        var info = await MediaProbe.ReadAsync(absolute, token).ConfigureAwait(false);
        if (!info.HasVideo || info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > Array.MaxLength / 4)
        {
            throw new InvalidDataException("素材没有有效的视频画面。");
        }
        return new(absolute, info, cacheBytes);
    }

    /// <summary>在源时间的左闭右开区间内按原始显示时间戳取帧，同一视频的并发请求依次处理。</summary>
    public async Task<VideoFrame> GetFrameAsync(double seconds, CancellationToken token = default)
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
            var seek = seconds;
            if (cache.First is null || cache.First.Value.Seconds > seconds ||
                !ended && cache.Last!.Value.Seconds + 2 < seconds)
            {
                Reset();
                decoder = new(path, info, seek);
            }
            while (!ended && (cache.Last is null || cache.Last.Value.Seconds < seconds))
            {
                var frame = await decoder!.NextAsync(stop.Token).ConfigureAwait(false);
                if (cache.Count == 0 && seek > 0 && (frame == null || frame.Seconds > seconds))
                {
                    seek = Math.Max(0, seek - Math.Max(.25, 2 * (seconds - seek)));
                    Reset();
                    decoder = new(path, info, seek);
                    continue;
                }
                if (frame is null)
                {
                    ended = true;
                    decoder.Dispose();
                    decoder = null;
                    break;
                }
                cache.AddLast(frame);
                while (CachedBytes > budget)
                {
                    cache.RemoveFirst();
                }
            }
            for (var node = cache.Last; node != null; node = node.Previous)
            {
                if (node.Value.Seconds <= seconds)
                {
                    return node.Value;
                }
            }
            return cache.First?.Value ?? throw new InvalidDataException("没有可读取的视频帧。");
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

    private void Reset()
    {
        decoder?.Dispose();
        decoder = null;
        cache.Clear();
        ended = false;
    }

    /// <summary>取消在途请求，关闭 FFmpeg 进程并释放帧缓存。</summary>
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
