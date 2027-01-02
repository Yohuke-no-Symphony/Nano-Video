using System.Diagnostics;
using System.Runtime.InteropServices;
using NanoVideo.Media;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class PreviewVideoFrames
{
    private readonly long budget;
    private readonly VideoFrameNeighborhood? neighbors;

    internal static PreviewVideoFrames CreateScrubCache()
    {
        var memory = GC.GetGCMemoryInfo();
        var budget = memory.TotalAvailableMemoryBytes / 64;
        // Only VideoToolbox can detach decoded NV12 planes into a longer-lived GPU cache.
        // Keep the BGRA budget unchanged and allow at most a second share from free headroom.
        var headroom = Math.Max(0, memory.HighMemoryLoadThresholdBytes - memory.MemoryLoadBytes);
        var extra = OperatingSystem.IsMacOS() ? Math.Min(budget, headroom / 16) : 0;
        return new(budget, cacheNeighbors: true, extraNativeBytes: extra);
    }

    internal PreviewVideoFrames(long budget = 64L * 1024 * 1024, bool cacheNeighbors = false, long extraNativeBytes = 0)
    {
        // Reserve disjoint space before seeking. A canceled decoder may already have stored
        // several intervals without returning a BGRA frame to trigger managed eviction.
        var nativeBytes = cacheNeighbors ? Math.Clamp(budget - 64L * 1024 * 1024, 0, budget / 4 * 3) : 0;
        this.budget = budget - nativeBytes;
        neighbors = nativeBytes > 0 ? new(nativeBytes + extraNativeBytes) : null;
    }

    internal long NeighborHits => neighbors?.Hits ?? 0;
    internal long NeighborBytes => neighbors?.Bytes ?? 0;

    private const int CACHE_FRAMES = 256;
    private readonly LinkedList<(VideoSource Source, string? Backend, nint Device, int Divisor,
        VideoFrameStorage Storage, double End, long Stored)> recent = [];
    private long bytes;
    private readonly Dictionary<VideoSource, ImportedVideo> imported = [];

    internal void Attach(VideoSource video, string directory, string path, MediaImportSettings? settings)
    {
        if (settings is { VideoProxy: true })
        {
            imported[video] = new(directory, path, settings);
        }
    }

    // Keep only decoded source intervals. Effects, scripts and the timeline must still run at the requested time.
    private VideoFrameStorage? Find(VideoSource source, double seconds, int divisor, nint device = 0,
        VideoReadTiming? timing = null)
    {
        lock (recent)
        {
            for (var node = recent.First; node is not null; node = node.Next)
            {
                var entry = node.Value;
                if (entry.Source == source && entry.Backend == source.Backend && entry.Device == device && entry.Divisor == divisor &&
                    new VideoFrameWindow(entry.Storage.Frame, entry.End).Contains(seconds))
                {
                    if (timing is not null)
                    {
                        timing.StoredAt = entry.Stored;
                    }
                    recent.Remove(node);
                    recent.AddFirst(node);
                    return entry.Storage.Retain();
                }
            }
            return null;
        }
    }

    private static long Size(VideoFrameStorage storage) => storage.Texture != 0
        ? (long)storage.Frame.Width * storage.Frame.Height * 4 : storage.Frame.Bgra.LongLength;

    private void Remember(VideoSource source, int divisor, VideoFrameStorage storage, double end, nint device = 0)
    {
        var size = Size(storage);
        if (size > budget)
        {
            return;
        }
        lock (recent)
        {
            recent.AddFirst((source, source.Backend, device, divisor, storage.Retain(), end, Stopwatch.GetTimestamp()));
            bytes += size;
            while (bytes > budget || recent.Count > CACHE_FRAMES)
            {
                var expired = recent.Last!.Value.Storage;
                bytes -= Size(expired);
                recent.RemoveLast();
                expired.Release();
            }
        }
    }

    internal async Task<VideoFrameStorage> AcquireOriginalAsync(VideoSource source, double seconds,
        PreviewRender? request, CancellationToken token, CancellationToken superseded = default, nint device = 0,
        bool prefetch = false)
    {
        token.ThrowIfCancellationRequested();
        superseded.ThrowIfCancellationRequested();
        var timing = request?.BeginVideoRead(seconds, prefetch);
        if (Find(source, seconds, 1, device, timing) is { } hit)
        {
            if (timing is not null)
            {
                timing.Path = "interval";
                request!.ScrubHits++;
            }
            return hit;
        }
        var blocking = !prefetch && request is not null ? Stopwatch.GetTimestamp() : 0;
        try
        {
            if ((long)source.Width * source.Height * 4 > budget)
            {
                return device == 0 ? await source.AcquireFrameAsync(seconds, token, superseded, timing).ConfigureAwait(false)
                    : await source.AcquireGpuFrameAsync(seconds, device, token, superseded, timing).ConfigureAwait(false);
            }
            var (original, end) = device == 0
                ? await source.AcquireWindowAsync(seconds, token, superseded, neighbors, timing).ConfigureAwait(false)
                : await source.AcquireGpuWindowAsync(seconds, device, token, superseded, neighbors, timing).ConfigureAwait(false);
            Remember(source, 1, original, end, device);
            return original;
        }
        finally
        {
            if (blocking != 0)
            {
                request!.ScrubVideoWait += Stopwatch.GetElapsedTime(blocking);
            }
        }
    }

    internal async Task<VideoFrame> ReadAsync(VideoSource source, double seconds, PreviewRender request,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Find(source, seconds, request.Divisor) is { } hit)
        {
            request.ProxyHits++;
            return hit.Publish();
        }
        var size = request.RasterSize(new(source.Width, source.Height));
        if (request.Divisor > 1 && imported.TryGetValue(source, out var archive) &&
            await archive.ReadAsync(source, seconds, token).ConfigureAwait(false) is { } disk)
        {
            var proxyFrame = disk.Frame.Width > size.Width || disk.Frame.Height > size.Height
                ? Scale(disk.Frame, size) : disk.Frame;
            var storage = new VideoFrameStorage(proxyFrame);
            Remember(source, request.Divisor, storage, disk.EndSeconds);
            request.ProxyHits++;
            return storage.Publish();
        }
        request.ProxyMisses++;
        var (original, end) = await source.AcquireWindowAsync(seconds, token).ConfigureAwait(false);
        VideoFrame frame;
        try
        {
            frame = await Task.Run(() => Scale(original.Frame, size), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
        }
        catch
        {
            original.Release();
            throw;
        }
        if (ReferenceEquals(frame, original.Frame))
        {
            return original.Publish();
        }
        original.Release();
        var proxy = new VideoFrameStorage(frame);
        Remember(source, request.Divisor, proxy, end);
        return proxy.Publish();
    }

    internal void Clear()
    {
        lock (recent)
        {
            foreach (var entry in recent)
            {
                entry.Storage.Release();
            }
            recent.Clear();
            imported.Clear();
            neighbors?.Dispose();
            bytes = 0;
        }
    }

    private static VideoFrame Scale(VideoFrame frame, SKSizeI size)
    {
        var sourceInfo = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var targetInfo = sourceInfo.WithSize(size);
        var pixels = GC.AllocateUninitializedArray<byte>(targetInfo.BytesSize);
        var input = GCHandle.Alloc(frame.Bgra, GCHandleType.Pinned);
        GCHandle output = default;
        try
        {
            output = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            using var source = new SKPixmap(sourceInfo, input.AddrOfPinnedObject(), sourceInfo.RowBytes);
            using var target = new SKPixmap(targetInfo, output.AddrOfPinnedObject(), targetInfo.RowBytes);
            return source.ScalePixels(target, new SKSamplingOptions(SKFilterMode.Linear))
                ? new(size.Width, size.Height, frame.Seconds, pixels) : frame;
        }
        finally
        {
            input.Free();
            if (output.IsAllocated)
            {
                output.Free();
            }
        }
    }
}
