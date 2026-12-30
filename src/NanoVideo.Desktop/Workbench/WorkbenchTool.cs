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
        if (panel == WorkbenchPanel.Properties)
        {
            Grid.SetRow(Footer, 1);
            DockHost.Child = new Grid { RowDefinitions = new("*,Auto"), Children = { Body, Footer } };
        }
        else
        {
            DockHost.Child = Body;
        }
    }

    public WorkbenchPanel Panel { get; }
    public bool IsPinnedInspector { get; init; }
    public bool DeferContentPresentation => false;
    internal ContentControl Footer { get; } = new()
    {
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
    };
    public Border DockHost { get; } = new();
    public ContentControl Body { get; } = new()
    {
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch
    };
}
