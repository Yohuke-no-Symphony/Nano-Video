using Avalonia;
using Avalonia.Controls;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class FloatingWorkbenchWindow : HostWindow
{
    private readonly DockControl surface;
    private readonly Func<FloatingWorkbenchWindow, bool> closing;

    public FloatingWorkbenchWindow(WorkbenchFactory factory, Func<FloatingWorkbenchWindow, bool> closing)
    {
        InitializeComponent();
        this.closing = closing;
        SurfaceHost.Content = surface = factory.CreateHost();
        WindowHeader.Attach(this);
        Opened += (_, _) => ShowTitle();
    }

    internal void ShowTitle(WorkbenchTool? active = null)
    {
        if (Window?.Layout is { } layout)
        {
            var current = active ?? layout.FocusedDockable as WorkbenchTool ??
                WorkbenchFactory.All(layout).OfType<WorkbenchTool>().FirstOrDefault();
            Title = Window.Title = current?.Title ?? "NanoVideo";
        }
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
        if (!closing(this))
        {
            e.Cancel = true;
            return;
        }
        IsTracked = false;
        surface.Layout = null;
        base.OnClosing(e);
    }
}
