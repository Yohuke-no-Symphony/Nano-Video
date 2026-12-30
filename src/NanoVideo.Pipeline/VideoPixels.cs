using System.Runtime.InteropServices;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class VideoPixels
{
    private nint handle;
    private VideoFrameStorage? borrowed;

    // 解码帧为只读快照。SKPicture 可能在解码缓存逐出该帧后重绘，像素必须活到 Skia 释放图像。
    internal static SKImage Borrow(VideoFrameStorage storage)
    {
        var frame = storage.Frame;
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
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
