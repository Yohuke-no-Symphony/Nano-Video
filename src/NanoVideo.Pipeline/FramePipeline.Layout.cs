using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private async Task LoadImageAsync(ProjectAsset asset, string path, CancellationToken token)
    {
        var image = await ImportedImage.OpenAsync(file.CacheProjectDirectory, path, asset.ImportSettings ?? new(), token)
            .ConfigureAwait(false);
        importedImages.Add(asset.Id, image);
        images.Add(asset.Id, image.Image);
    }

    private LayerLayout Placement(Clip clip, ImportedImage image) =>
        LayerLayout.Place(Size, clip.Box, image.LogicalSize, image.AlphaBounds);

    public SKRect ContentBounds(Clip clip)
    {
        if (clip.AssetId is { } id)
        {
            if (importedImages.TryGetValue(id, out var image))
            {
                return Placement(clip, image).Bounds;
            }
            if (videos.TryGetValue(id, out var video))
            {
                return LayerLayout.Place(Size, clip.Box, new(video.Width, video.Height)).Bounds;
            }
        }
        return LayerLayout.Place(Size, clip.Box).Bounds;
    }

    public ClipTransform LocalTransform(Clip clip, ClipTransform transform)
    {
        if (clip.Box is null)
        {
            return transform;
        }
        var bounds = ContentBounds(clip);
        return transform with
        {
            Anchor = new((bounds.Left + bounds.Width * transform.Anchor.X) / Size.Width,
                (bounds.Top + bounds.Height * transform.Anchor.Y) / Size.Height)
        };
    }

    private static void DrawPlacedImage(SKCanvas canvas, ImportedImage image, LayerLayout placement, bool crop,
        int divisor = 1, bool? allowLossy = null)
    {
        using var save = new SKAutoCanvasRestore(canvas);
        if (crop)
        {
            canvas.ClipRect(placement.Bounds);
        }
        image.Draw(canvas, placement.Image, divisor, allowLossy);
    }

    private static void DrawPlacedImage(SKCanvas canvas, SKImage image, LayerLayout placement, bool crop)
    {
        using var save = new SKAutoCanvasRestore(canvas);
        if (crop)
        {
            canvas.ClipRect(placement.Bounds);
        }
        canvas.DrawImage(image, placement.Image, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }
}
