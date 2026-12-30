using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed class ShaderImage() : SafeHandleZeroOrMinusOneIsInvalid(true)
{
    // Skia 可能延迟读取或持有画面。最后一个图像引用释放后，原生层才能复用这块回读缓冲。
    internal SKImage Take(SKImageInfo info)
    {
        try
        {
            var pixels = IsInvalid ? 0 : ShaderNative.ImagePixels(this, checked((nuint)info.RowBytes * (nuint)info.Height));
            if (pixels == 0)
            {
                throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
            }
            using var map = new SKPixmap(info, pixels, info.RowBytes);
            return SKImage.FromPixels(map, static (_, owner) => ((ShaderImage)owner).Dispose(), this)
                ?? throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    protected override bool ReleaseHandle()
    {
        ShaderNative.ReleaseImage(handle);
        return true;
    }
}
