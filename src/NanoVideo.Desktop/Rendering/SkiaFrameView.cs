using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class SkiaFrameView : Control
{
    private static readonly IBrush background = Brush.Parse("#0F1217");
    private static readonly DrawingBrush checker = new()
    {
        TileMode = TileMode.Tile,
        DestinationRect = new(0, 0, 16, 16, RelativeUnit.Absolute),
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing { Brush = Brush.Parse("#2C3035"), Geometry = Geometry.Parse("M0,0 H16 V16 H0 Z") },
                new GeometryDrawing { Brush = Brush.Parse("#3C4046"), Geometry = Geometry.Parse("M0,0 H8 V8 H0 Z M8,8 H16 V16 H8 Z") }
            }
        }
    };
    private Action<SKCanvas, GRContext?>? renderFrame;
    private PreviewSample? unbufferedSample;
    private SKSizeI size;
    private event Action? presented;

    internal bool? TransparencyGrid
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

    public void Present(SKSizeI dimensions, Action<SKCanvas, GRContext?> draw, PreviewSample? sample = null)
    {
        size = dimensions;
        renderFrame = draw;
        unbufferedSample = sample;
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
            mirror.TransparencyGrid = TransparencyGrid;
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

        // Keep the backdrop outside recorded commands and Metal textures so toggling it reuses the same frame.
        if (TransparencyGrid is { } grid && size.Width > 0 && size.Height > 0)
        {
            var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
            var bounds = new Rect(Bounds.Size).CenterRect(new Rect(0, 0, size.Width * scale, size.Height * scale));
            context.FillRectangle(grid ? checker : background, bounds);
        }
        if (unbufferedSample is { } sample)
        {
            sample.UiRecorded = Stopwatch.GetTimestamp();
            unbufferedSample = null;
        }
        context.Custom(new SkiaFrameOperation(new(Bounds.Size), size, GpuCacheMiB, renderFrame));
    }
}
