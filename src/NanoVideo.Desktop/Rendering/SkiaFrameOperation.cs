using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class SkiaFrameOperation(Rect bounds, SKSizeI size, int cacheMiB,
    Func<SKCanvas, GRContext?, PlaybackDraw> draw) : ICustomDrawOperation
{
    public Rect Bounds { get; } = bounds;
    internal Func<double, (long Slot, bool DueSoon)?>? PlaybackSlot { get; init; }
    internal Action<PlaybackPass>? Trace { get; init; }
    public bool HitTest(Point point) => Bounds.Contains(point);
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

    public void Render(ImmediateDrawingContext context) => RenderFrame(context, out _);

    internal PlaybackDraw RenderFrame(ImmediateDrawingContext context, out long acquired)
    {
        using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
        acquired = Trace is null || lease is null ? 0 : Stopwatch.GetTimestamp();
        if (lease is null)
        {
            return default;
        }

        var gpu = lease.GrContext;
        PreviewGpuCache.Configure(gpu, size, cacheMiB);
        var canvas = lease.SkCanvas;
        using var save = new SKAutoCanvasRestore(canvas);
        var scale = (float)Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        canvas.Translate((float)(Bounds.Width - scale * size.Width) / 2, (float)(Bounds.Height - scale * size.Height) / 2);
        canvas.Scale(scale);
        canvas.ClipRect(SKRect.Create(size.Width, size.Height));
        return draw(canvas, gpu);
    }

    public void Dispose()
    {
    }
}
