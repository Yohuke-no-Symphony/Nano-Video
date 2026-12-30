using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Desktop.Assets;

internal static class AudioThumbnail
{
    internal static async Task<byte[]> RenderAsync(string path, int size, CancellationToken token)
    {
        var peaks = await AudioOverview.ReadPeaksAsync(path, size, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var height = Math.Max(1, size / 2);
        using var surface = SKSurface.Create(new SKImageInfo(size, height));
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { Color = new SKColor(0x66, 0xDD, 0xA6) };
        var center = height * .5f;
        var baseline = Math.Max(1, height / 48);
        for (var x = 0; x < size; x++)
        {
            var radius = Math.Max(baseline, Math.Min(1, peaks[x]) * height * .46f);
            surface.Canvas.DrawRect(x, center - radius, 1, radius * 2, paint);
        }
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
