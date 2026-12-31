using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed class ShaderImage() : SafeHandleZeroOrMinusOneIsInvalid(true)
{
    // Skia can defer reads or retain frames. Reuse this native readback buffer only after the last image reference is released.
    internal SKImage Take(SKImageInfo info, ShaderTransfers? transfers = null)
    {
        try
        {
            var pixels = IsInvalid ? 0 : ShaderNative.ImagePixels(this, checked((nuint)info.RowBytes * (nuint)info.Height));
            if (pixels == 0)
            {
                throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
            }
            transfers?.Include(this);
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
