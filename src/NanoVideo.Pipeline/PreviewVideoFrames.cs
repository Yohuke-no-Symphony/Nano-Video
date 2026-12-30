using System.Runtime.InteropServices;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class PreviewVideoFrames(long budget = 64L * 1024 * 1024)
{
    private const int CACHE_FRAMES = 256;
    private readonly LinkedList<(VideoSource Source, string? Backend, int Divisor, VideoFrameStorage Storage, double End)> recent = [];
    private long bytes;

    // Keep only decoded source intervals. Effects, scripts and the timeline must still run at the requested time.
    private VideoFrameStorage? Find(VideoSource source, double seconds, int divisor)
    {
        lock (recent)
        {
            for (var node = recent.First; node is not null; node = node.Next)
            {
                var entry = node.Value;
                if (entry.Source == source && entry.Backend == source.Backend && entry.Divisor == divisor &&
                    new VideoFrameWindow(entry.Storage.Frame, entry.End).Contains(seconds))
                {
                    recent.Remove(node);
                    recent.AddFirst(node);
                    return entry.Storage.Retain();
                }
            }
            return null;
        }
    }

    private void Remember(VideoSource source, int divisor, VideoFrameStorage storage, double end)
    {
        var size = storage.Frame.Bgra.LongLength;
        if (size > budget)
        {
            return;
        }
        lock (recent)
        {
            recent.AddFirst((source, source.Backend, divisor, storage.Retain(), end));
            bytes += size;
            while (bytes > budget || recent.Count > CACHE_FRAMES)
            {
                var expired = recent.Last!.Value.Storage;
                bytes -= expired.Frame.Bgra.LongLength;
                recent.RemoveLast();
                expired.Release();
            }
        }
    }

    internal async Task<VideoFrameStorage> AcquireOriginalAsync(VideoSource source, double seconds,
        PreviewRender? request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Find(source, seconds, 1) is { } hit)
        {
            if (request is not null)
            {
                request.ScrubHits++;
            }
            return hit;
        }
        if ((long)source.Width * source.Height * 4 > budget)
        {
            return await source.AcquireFrameAsync(seconds, token).ConfigureAwait(false);
        }
        var (original, end) = await source.AcquireWindowAsync(seconds, token).ConfigureAwait(false);
        Remember(source, 1, original, end);
        return original;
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
        request.ProxyMisses++;
        var size = request.RasterSize(new(source.Width, source.Height));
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
