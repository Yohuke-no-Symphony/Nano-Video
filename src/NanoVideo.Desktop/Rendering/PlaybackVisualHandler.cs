using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Rendering.Composition;

namespace NanoVideo.Desktop.Rendering;

// Run on the compositor clock so prefetched frames can still be presented between UI callbacks.
internal sealed class PlaybackVisualHandler : CompositionCustomVisualHandler
{
    internal static object Stop { get; } = new();
    private SkiaFrameOperation? frame;
    private readonly PlaybackRedraw redraw = new();
    private readonly Guid visual = Guid.NewGuid();
    private bool scheduled;
    private long lastUpdate;

    public override void OnMessage(object message)
    {
        if (message == Stop)
        {
            frame = null;
            return;
        }
        frame = (SkiaFrameOperation)message;
        redraw.Reset();
        lastUpdate = 0;
        Invalidate();
        if (!scheduled)
        {
            scheduled = true;
            RegisterForNextAnimationFrameUpdate();
        }
    }

    public override void OnAnimationFrameUpdate()
    {
        var now = Stopwatch.GetTimestamp();
        var interval = lastUpdate == 0 ? 0 : Stopwatch.GetElapsedTime(lastUpdate, now).TotalSeconds;
        lastUpdate = now;
        if (frame?.PlaybackSlot?.Invoke(redraw.Lead(interval)) is not { } window)
        {
            scheduled = false;
            return;
        }
        if (redraw.Request(window.Slot, window.DueSoon, now))
        {
            Invalidate();
        }
        RegisterForNextAnimationFrameUpdate();
    }

    public override void OnRender(ImmediateDrawingContext context)
    {
        if (frame is not { } current)
        {
            return;
        }
        var render = Stopwatch.GetTimestamp();
        var requested = redraw.RequestedAt;
        var result = current.RenderFrame(context, out var canvas);
        redraw.Drawn(result.Slot, result.Selected == 0 ? render : result.Selected);
        current.Trace?.Invoke(new(visual, lastUpdate, requested, render, canvas, result, Stopwatch.GetTimestamp()));
    }
}
