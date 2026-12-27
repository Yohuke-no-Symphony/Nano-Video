using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using SkiaSharp;

namespace VisualMusic.Desktop.Rendering;

internal sealed class SkiaFrameView : Control
{
    private Action<SKCanvas, GRContext?>? renderFrame;
    private SKSizeI size;

    public void Present(SKSizeI dimensions, Action<SKCanvas, GRContext?> draw)
    {
        size = dimensions;
        renderFrame = draw;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (renderFrame is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        context.Custom(new SkiaFrameOperation(new(Bounds.Size), size, renderFrame));
    }
}
