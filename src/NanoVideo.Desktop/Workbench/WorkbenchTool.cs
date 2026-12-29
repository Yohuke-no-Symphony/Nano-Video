using Avalonia.Controls;
using Dock.Controls.DeferredContentControl;
using Dock.Model.Mvvm.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed class WorkbenchTool : Tool, IDeferredContentPresentation
{
    public WorkbenchTool(WorkbenchPanel panel)
    {
        Panel = panel;
        Id = panel.ToString();
        Title = UiLanguage.Get("Panel." + panel);
        CanClose = true;
        CanPin = false;
        CanFloat = true;
        CanDockAsDocument = false;
        DockHost.Child = Body;
    }

    public WorkbenchPanel Panel { get; }
    public bool IsPinnedInspector { get; init; }
    public bool DeferContentPresentation => false;
    public Border DockHost { get; } = new();
    public ContentControl Body { get; } = new()
    {
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch
    };
}
