using Avalonia;
using Avalonia.Controls;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;

namespace VisualMusic.Desktop.Workbench;

internal sealed class FloatingWorkbenchWindow : HostWindow
{
    private readonly DockControl surface;
    private readonly Action<FloatingWorkbenchWindow> closing;

    public FloatingWorkbenchWindow(WorkbenchFactory factory, Action<FloatingWorkbenchWindow> closing)
    {
        this.closing = closing;
        MinWidth = 240;
        MinHeight = 160;
        Content = surface = factory.CreateHost();
    }

    protected override Type StyleKeyOverride => typeof(Window);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty && surface is not null)
        {
            surface.Layout = change.NewValue as IRootDock;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        IsTracked = false;
        closing(this);
        surface.Layout = null;
        base.OnClosing(e);
    }
}
