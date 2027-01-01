using System.Runtime.InteropServices;
using NanoVideo.Media;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class VideoPixels
{
    private nint handle;
    private VideoFrameStorage? borrowed;

    // Decoded frames are read-only snapshots. SKPicture can redraw after cache eviction, so pixels must remain valid until Skia releases the image.
    internal static SKImage Borrow(VideoFrameStorage storage)
    {
        var frame = storage.Frame;
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        if (storage.Texture != 0)
        {
            var session = GpuRenderSession.Current ?? throw new InvalidOperationException("GPU frame outside render session");
            // The native texture converter only accepts opaque YUV surfaces and writes alpha = 1.
            return session.Import(storage.Texture, info.WithAlphaType(SKAlphaType.Opaque), storage.Retain().Release)
                ?? throw new InvalidOperationException(NanoVideo.Localization.LanguageCatalog.Get("PipelineShaderInput"));
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(frame.Bgra.Length, info.BytesSize);
        var owner = new VideoPixels();
        var pin = GCHandle.Alloc(frame.Bgra, GCHandleType.Pinned);
        owner.handle = GCHandle.ToIntPtr(pin);
        owner.borrowed = storage.Retain();
        try
        {
            using var map = new SKPixmap(info, pin.AddrOfPinnedObject(), info.RowBytes);
            return SKImage.FromPixels(map, static (_, state) => ((VideoPixels)state).Release(), owner)
                ?? throw new InvalidOperationException(NanoVideo.Localization.LanguageCatalog.Get("PipelineShaderInput"));
        }
        catch
        {
            owner.Release();
            throw;
        }
    }

    private void Release()
    {
        var pin = Interlocked.Exchange(ref handle, 0);
        if (pin != 0)
        {
            GCHandle.FromIntPtr(pin).Free();
            Interlocked.Exchange(ref borrowed, null)?.Release();
        }
    }
}
