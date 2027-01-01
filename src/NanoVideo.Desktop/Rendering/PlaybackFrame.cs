using System.Diagnostics;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PlaybackFrame(PreviewRequest request, SKPicture picture, GpuTexture? prepared = null)
{
    private int references = 1;
    private volatile bool drawing;
    private MetalTexture? composite;
    private SKImage? reduced;
    internal GpuTexture? Prepared { get; } = prepared;

    internal PreviewRequest Request { get; } = request;
    internal SKPicture Picture { get; } = picture;
    internal bool Drawn { get; set; }
    internal bool HasComposite => Prepared is not null || Volatile.Read(ref composite) is not null;
    internal bool CanPrecompose => Prepared is null && !Request.InteractiveSeek && Request.Profile is null or { OutputDivisor: 1, Simplified: false };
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
        if (Prepared is { } output)
        {
            var sample = Request.Sample is { Draws: 0 } first ? first : null;
            var size = Request.Pipeline.Size;
            var started = sample is null ? 0 : Stopwatch.GetTimestamp();
            using var detail = Magnify(output, size, canvas.TotalMatrix, context);
            if (sample is not null)
            {
                if (detail is not null)
                {
                    sample.Magnification = Stopwatch.GetElapsedTime(started);
                }
                started = Stopwatch.GetTimestamp();
            }
            var source = detail ?? output;
            using var image = context is null ? null : source.Borrow(context, PreviewGpuCache.GetDevice(context));
            if (sample is not null && context is not null)
            {
                sample.TextureImport = Stopwatch.GetElapsedTime(started);
            }
            if (image is not null)
            {
                canvas.DrawImage(image, SKRect.Create(size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear));
                return true;
            }
            // A software mirror cannot sample the shared image. Read it once from its owning context.
            var fallback = Volatile.Read(ref reduced);
            if (fallback is null)
            {
                started = sample is null ? 0 : Stopwatch.GetTimestamp();
                fallback = output.Readback();
                if (sample is not null)
                {
                    sample.WindowReadback = Stopwatch.GetElapsedTime(started);
                }
                if (Interlocked.CompareExchange(ref reduced, fallback, null) is { } existing)
                {
                    fallback.Dispose();
                    fallback = existing;
                }
            }
            canvas.DrawImage(fallback, SKRect.Create(size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear));
            return false;
        }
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

    private GpuTexture? Magnify(GpuTexture source, SKSizeI size, SKMatrix matrix, GRContext? context)
    {
        if (context is null || Request.Profile is { OutputDivisor: > 1 } || FitsCanvas(matrix) ||
            matrix.ScaleX <= 1 || matrix.ScaleY <= 1)
        {
            return null;
        }
        var width = (int)Math.Ceiling(size.Width * matrix.ScaleX);
        var height = (int)Math.Ceiling(size.Height * matrix.ScaleY);
        var limit = Math.Min(context.MaxRenderTargetSize, context.MaxTextureSize);
        return width > 0 && height > 0 && width <= limit && height <= limit &&
            (long)width * height * 4 <= context.GetResourceCacheLimit()
            ? source.Replay(Picture, size, new(width, height)) : null;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
            composite?.ReleaseReference();
            reduced?.Dispose();
            if (Prepared is { } texture)
            {
                texture.ReleaseFrame(Picture);
            }
            else
            {
                Picture.Dispose();
            }
        }
    }
}
