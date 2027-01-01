using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Rendering.Composition;

namespace NanoVideo.Desktop.Rendering;

// Run on the compositor clock so prefetched frames can still be presented between UI callbacks.
internal sealed class PlaybackVisualHandler : CompositionCustomVisualHandler
{
    internal static object Stop { get; } = new();
    private SkiaFrameOperation? frame;
    private long? lastSlot;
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
        lastSlot = null;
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
        if (frame?.PlaybackSlot?.Invoke(interval) is not { } window)
        {
            scheduled = false;
            return;
        }
        if (window.Slot != lastSlot || window.DueSoon)
        {
            lastSlot = window.Slot;
            Invalidate();
        }
        RegisterForNextAnimationFrameUpdate();
    }

    public override void OnRender(ImmediateDrawingContext context) => frame?.Render(context);
}
