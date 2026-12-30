using NanoVideo.Core.Projects;
using SkiaSharp;
using NanoVideo.Localization;

namespace NanoVideo.Rendering;

/// <summary>Maps source image coordinates into layer bounds on the canvas.</summary>
public readonly record struct LayerLayout(SKRect Bounds, SKRect Image)
{
    /// <summary>Finds the smallest rectangle containing pixels with nonzero alpha. Fully transparent images retain their original bounds.</summary>
    public static SKRect AlphaBounds(SKImage image)
    {
        var left = image.Width;
        var top = image.Height;
        var right = 0;
        var bottom = 0;
        using var mask = new SKBitmap(image.Width, image.Height, SKColorType.Alpha8, SKAlphaType.Premul);
        if (!image.ReadPixels(mask.Info, mask.GetPixels(), mask.RowBytes, 0, 0))
        {
            throw new InvalidDataException(LanguageCatalog.Get("RenderAlphaReadFailed"));
        }
        var pixels = mask.GetPixelSpan();
        for (var y = 0; y < image.Height; y++)
        {
            var row = pixels.Slice(y * mask.RowBytes, image.Width);
            var first = row.IndexOfAnyExcept((byte)0);
            if (first < 0)
            {
                continue;
            }
            left = Math.Min(first, left);
            right = Math.Max(right, row.LastIndexOfAnyExcept((byte)0) + 1);
            top = Math.Min(top, y);
            bottom = y + 1;
        }
        return right > left ? new(left, top, right, bottom) : SKRect.Create(image.Width, image.Height);
    }

    /// <summary>Centers the layout box on the canvas while preserving source pixels outside the visible area.</summary>
    public static LayerLayout Place(SKSizeI size, LayerBox? box, SKSizeI image = default, SKRect alpha = default)
    {
        var width = (float)(box?.Width ?? size.Width);
        var height = (float)(box?.Height ?? size.Height);
        var bounds = SKRect.Create((size.Width - width) / 2, (size.Height - height) / 2, width, height);
        if (image.Width <= 0 || image.Height <= 0)
        {
            return new(bounds, bounds);
        }
        var crop = box?.Fit == ImageFit.Visible && !alpha.IsEmpty ? alpha : SKRect.Create(image.Width, image.Height);
        var cover = box is null || box.Fit == ImageFit.Cover;
        var scale = cover ? Math.Max(width / crop.Width, height / crop.Height) :
            Math.Min(width / crop.Width, height / crop.Height);
        var visible = SKRect.Create(bounds.MidX - crop.Width * scale / 2, bounds.MidY - crop.Height * scale / 2,
            crop.Width * scale, crop.Height * scale);
        return new(cover ? bounds : visible, SKRect.Create(visible.Left - crop.Left * scale,
            visible.Top - crop.Top * scale, image.Width * scale, image.Height * scale));
    }
}
