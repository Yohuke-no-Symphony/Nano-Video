using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PlaybackFrame(PreviewRequest request, SKPicture picture)
{
    private int references = 1;
    private volatile bool drawing;
    private MetalTexture? composite;
    private SKImage? reduced;

    internal PreviewRequest Request { get; } = request;
    internal SKPicture Picture { get; } = picture;
    internal bool Drawn { get; set; }
    internal bool HasComposite => Volatile.Read(ref composite) is not null;
    internal bool CanPrecompose => !Request.InteractiveSeek && Request.Profile is null or { OutputDivisor: 1, Simplified: false };
    internal bool CanQueueAt(double position) => CanPrecompose && Request.Slot.Seconds > position;
    // The queue holds a reference. Skip precomposition once a frame is displayed or evicted.
    internal bool AwaitingDisplay => !drawing && Volatile.Read(ref references) > 1;

    // Replay vector commands at high zoom to retain device-pixel precision for text and lines.
    internal static bool FitsCanvas(SKMatrix matrix) =>
        matrix.ScaleX is > 0 and <= 1 && matrix.ScaleY is > 0 and <= 1 &&
        matrix.SkewX == 0 && matrix.SkewY == 0 && matrix.Persp0 == 0 && matrix.Persp1 == 0 && matrix.Persp2 == 1;

    // Lend a frame only while the queue holds it. The window and mirror can draw it in concurrent callbacks.
    internal void Retain() => Interlocked.Increment(ref references);

    internal bool Precompose(GRContext context, MetalTexturePool textures)
    {
        var size = Request.Pipeline.Size;
        var limit = Math.Min(context.MaxRenderTargetSize, context.MaxTextureSize);
        if (size.Width > limit || size.Height > limit)
        {
            return false;
        }
        var texture = textures.Rent(size, out var reused);
        try
        {
            if (texture.IsInvalid)
            {
                return false;
            }
            using var backend = texture.Backend();
            using var surface = SKSurface.Create(context, backend, MetalTexture.ORIGIN, 0, SKColorType.Bgra8888);
            if (surface is null)
            {
                return false;
            }
            surface.Canvas.Clear();
            surface.Canvas.DrawPicture(Picture);
            context.Flush(submit: true, synchronous: true);
            if (Request.Sample is { } sample)
            {
                sample.ReusedTexture = reused;
            }
            Volatile.Write(ref composite, texture);
            return true;
        }
        finally
        {
            if (composite != texture)
            {
                texture.ReleaseReference();
            }
        }
    }

    internal bool Draw(SKCanvas canvas, GRContext? context)
    {
        drawing = true;
        if (Request.Profile is { OutputDivisor: > 1 } profile)
        {
            var logical = Request.Pipeline.Size;
            var scene = Volatile.Read(ref reduced);
            if (scene is null)
            {
                // A mirror may realize the same image concurrently. Both callers hold a frame lease.
                scene = PreviewRender.SceneImage(Picture, logical, profile.OutputSize(logical));
                if (Interlocked.CompareExchange(ref reduced, scene, null) is { } shared)
                {
                    scene.Dispose();
                    scene = shared;
                }
            }
            canvas.DrawImage(scene, SKRect.Create(logical.Width, logical.Height), new SKSamplingOptions(SKFilterMode.Linear));
            return false;
        }
        if (context is not null && Volatile.Read(ref composite) is { } texture &&
            texture.Device == PreviewGpuCache.GetDevice(context) && FitsCanvas(canvas.TotalMatrix))
        {
            using var image = texture.Borrow(context);
            if (image is not null)
            {
                canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
                return true;
            }
        }
        canvas.DrawPicture(Picture);
        return false;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
            composite?.ReleaseReference();
            reduced?.Dispose();
            Picture.Dispose();
        }
    }
}
