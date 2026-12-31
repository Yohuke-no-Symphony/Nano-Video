using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Workbench;

// Docking and collapsing a section can hide any ancestor without detaching the preview.
internal sealed class InspectorVisibility
{
    private readonly Action<bool> changed;
    private Visual[] ancestors = [];
    private bool visible;

    public InspectorVisibility(Control control, Action<bool> changed)
    {
        this.changed = changed;
        control.AttachedToVisualTree += (_, _) => Attach(control);
        control.DetachedFromVisualTree += (_, _) => Detach();
        if (control.IsAttachedToVisualTree())
        {
            Attach(control);
        }
    }

    private void Attach(Control control)
    {
        ancestors = [control, .. control.GetVisualAncestors()];
        foreach (var visual in ancestors)
        {
            visual.PropertyChanged += OnChanged;
        }
        Refresh();
    }

    private void Detach()
    {
        foreach (var visual in ancestors)
        {
            visual.PropertyChanged -= OnChanged;
        }
        ancestors = [];
        Refresh();
    }

    private void OnChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var next = ancestors.Length != 0 && ancestors.All(visual => visual.IsVisible);
        if (next != visible)
        {
            visible = next;
            changed(next);
        }
    }
}
