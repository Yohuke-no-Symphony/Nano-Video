using System.Runtime.InteropServices;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class PreviewVideoFrames
{
    private const long CACHE_BYTES = 64L * 1024 * 1024;
    private const int CACHE_FRAMES = 256;
    private readonly LinkedList<(VideoSource Source, string? Backend, int Divisor, VideoFrameWindow Window)> recent = [];
    private long bytes;

    internal async Task<VideoFrame> ReadAsync(VideoSource source, double seconds, PreviewRender request,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Reuse decoded source frames only. Each version opens a separate VideoSource and evaluates edits, scripts and composites again.
        lock (recent)
        {
            for (var node = recent.First; node is not null; node = node.Next)
            {
                var entry = node.Value;
                if (entry.Source == source && entry.Backend == source.Backend && entry.Divisor == request.Divisor &&
                    entry.Window.Contains(seconds))
                {
                    recent.Remove(node);
                    recent.AddFirst(node);
                    request.ProxyHits++;
                    return entry.Window.Frame;
                }
            }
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
        if (frame.Bgra.LongLength <= CACHE_BYTES)
        {
            lock (recent)
            {
                recent.AddFirst((source, source.Backend, request.Divisor, new(frame, end)));
                bytes += frame.Bgra.LongLength;
                while (bytes > CACHE_BYTES || recent.Count > CACHE_FRAMES)
                {
                    bytes -= recent.Last!.Value.Window.Frame.Bgra.LongLength;
                    recent.RemoveLast();
                }
            }
        }
        return frame;
    }

    internal void Clear()
    {
        lock (recent)
        {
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
