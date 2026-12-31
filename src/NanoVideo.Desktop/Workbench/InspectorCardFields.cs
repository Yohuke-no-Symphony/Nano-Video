using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorCardFields : StackPanel
{
    private Action<StackPanel>? pending;

    internal void Populate(Action<StackPanel> build, bool defer)
    {
        if (!defer)
        {
            build(this);
            return;
        }
        // Reserve space for the first few rows until the scroll viewer measures this editor.
        MinHeight = 96;
        pending = build;
        EffectiveViewportChanged += OnViewportChanged;
    }

    internal void Collapse()
    {
        CancelPending();
        Children.Clear();
    }

    private void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs args)
    {
        if (args.EffectiveViewport.Intersects(new Rect(Bounds.Size)))
        {
            EnsurePopulated();
        }
    }

    internal void EnsurePopulated()
    {
        if (pending is { } build)
        {
            // Keep realized fields and local drafts when scrolling away and back.
            CancelPending();
            build(this);
        }
    }

    private void CancelPending()
    {
        EffectiveViewportChanged -= OnViewportChanged;
        pending = null;
        MinHeight = 0;
    }
}
