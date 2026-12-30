using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class SkiaFrameView : Control
{
    private Action<SKCanvas, GRContext?>? renderFrame;
    private SKSizeI size;
    private event Action? presented;

    internal int GpuCacheMiB
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                RefreshFrame();
            }
        }
    }

    public void Present(SKSizeI dimensions, Action<SKCanvas, GRContext?> draw)
    {
        size = dimensions;
        renderFrame = draw;
        RefreshFrame();
    }

    internal void RefreshFrame()
    {
        InvalidateVisual();
        presented?.Invoke();
    }

    public SkiaFrameView CreateMirror()
    {
        var mirror = new SkiaFrameView();
        void Refresh()
        {
            // Replay the evaluated composition. Never feed its result back into a material.
            mirror.size = size;
            mirror.renderFrame = renderFrame;
            mirror.GpuCacheMiB = GpuCacheMiB;
            mirror.InvalidateVisual();
        }
        mirror.AttachedToVisualTree += (_, _) =>
        {
            presented += Refresh;
            Refresh();
        };
        mirror.DetachedFromVisualTree += (_, _) =>
        {
            presented -= Refresh;
            mirror.renderFrame = null;
        };
        return mirror;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (renderFrame is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        context.Custom(new SkiaFrameOperation(new(Bounds.Size), size, GpuCacheMiB, renderFrame));
    }
}
