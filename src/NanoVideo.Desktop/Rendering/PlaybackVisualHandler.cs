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

    public override void OnMessage(object message)
    {
        if (message == Stop)
        {
            frame = null;
            return;
        }
        frame = (SkiaFrameOperation)message;
        lastSlot = null;
        Invalidate();
        if (!scheduled)
        {
            scheduled = true;
            RegisterForNextAnimationFrameUpdate();
        }
    }

    public override void OnAnimationFrameUpdate()
    {
        if (frame?.PlaybackSlot?.Invoke() is not { } slot)
        {
            scheduled = false;
            return;
        }
        if (slot != lastSlot)
        {
            lastSlot = slot;
            Invalidate();
        }
        RegisterForNextAnimationFrameUpdate();
    }

    public override void OnRender(ImmediateDrawingContext context) => frame?.Render(context);
}
