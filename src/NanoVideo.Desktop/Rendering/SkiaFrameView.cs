using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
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
    private Func<SKCanvas, GRContext?, PlaybackDraw>? renderFrame;
    private Action<PlaybackPass>? trace;
    private PreviewSample? unbufferedSample;
    private Func<double, (long Slot, bool DueSoon)?>? playbackSlot;
    private CompositionCustomVisual? playback;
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
                RefreshView();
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
                RefreshView();
            }
        }
    }

    public void Present(SKSizeI dimensions, Action<SKCanvas, GRContext?> draw, PreviewSample? sample = null,
        Func<double, (long Slot, bool DueSoon)?>? slot = null)
    {
        PresentFrame(dimensions, (canvas, context) =>
        {
            draw(canvas, context);
            return default;
        }, sample, slot, null);
    }

    internal void PresentFrame(SKSizeI dimensions, Func<SKCanvas, GRContext?, PlaybackDraw> draw,
        PreviewSample? sample, Func<double, (long Slot, bool DueSoon)?>? slot, Action<PlaybackPass>? observe)
    {
        trace = observe;
        size = dimensions;
        renderFrame = draw;
        unbufferedSample = sample;
        playbackSlot = slot;
        RefreshView();
    }

    internal bool HasPlaybackVisual => playback is not null;

    internal void RefreshView()
    {
        UpdatePlayback();
        InvalidateVisual();
        presented?.Invoke();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdatePlayback();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopPlayback();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdatePlayback();
    }

    private void UpdatePlayback()
    {
        if (playbackSlot is null || renderFrame is null || Bounds.Width <= 0 || Bounds.Height <= 0 ||
            ElementComposition.GetElementVisual(this) is not { } element)
        {
            StopPlayback();
            return;
        }
        if (playback is null)
        {
            playback = element.Compositor.CreateCustomVisual(new PlaybackVisualHandler());
            ElementComposition.SetElementChildVisual(this, playback);
        }
        playback.Size = new(Bounds.Width, Bounds.Height);
        playback.SendHandlerMessage(new SkiaFrameOperation(new(Bounds.Size), size, GpuCacheMiB, renderFrame)
        {
            PlaybackSlot = playbackSlot, Trace = trace
        });
    }

    private void StopPlayback()
    {
        if (playback is not null)
        {
            playback.SendHandlerMessage(PlaybackVisualHandler.Stop);
            ElementComposition.SetElementChildVisual(this, null);
            playback = null;
        }
    }

    public SkiaFrameView CreateMirror()
    {
        var mirror = new SkiaFrameView();
        void Refresh()
        {
            // Replay the evaluated composition. Never feed its result back into a material.
            mirror.size = size;
            mirror.renderFrame = renderFrame;
            mirror.playbackSlot = playbackSlot;
            mirror.trace = trace;
            mirror.GpuCacheMiB = GpuCacheMiB;
            mirror.TransparencyGrid = TransparencyGrid;
            mirror.RefreshView();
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
            mirror.playbackSlot = null;
            mirror.trace = null;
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
        if (playback is null)
        {
            context.Custom(new SkiaFrameOperation(new(Bounds.Size), size, GpuCacheMiB, renderFrame));
        }
    }
}
