using System.Collections.Concurrent;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly ConcurrentDictionary<Guid, Lazy<SKRect>> alphaBounds = new();

    private LayerLayout Placement(Clip clip, SKImage image)
    {
        var visible = clip.Box?.Fit == ImageFit.Visible && clip.AssetId is { } id
            ? alphaBounds.GetOrAdd(id, _ => new(() => LayerLayout.AlphaBounds(image))).Value : default;
        return LayerLayout.Place(Size, clip.Box, new(image.Width, image.Height), visible);
    }

    public SKRect ContentBounds(Clip clip)
    {
        if (clip.AssetId is { } id)
        {
            if (images.TryGetValue(id, out var image))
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
