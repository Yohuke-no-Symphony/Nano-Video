using Avalonia.Controls;
using Dock.Controls.DeferredContentControl;
using Dock.Model.Mvvm.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed class WorkbenchTool : Tool, IDeferredContentPresentation
{
    private bool previewExpanded = true;

    public WorkbenchTool(WorkbenchPanel panel)
    {
        Panel = panel;
        Id = panel.ToString();
        Title = UiLanguage.Get("Panel." + panel);
        CanClose = true;
        CanPin = false;
        CanFloat = true;
        CanDockAsDocument = false;
        if (panel is WorkbenchPanel.Properties or WorkbenchPanel.Styles)
        {
            Grid.SetRow(Footer, 1);
            Grid.SetRow(Preview, 2);
            DockHost.Child = new Grid { RowDefinitions = new("*,Auto,Auto"), Children = { Body, Footer, Preview } };
            DockHost.SizeChanged += (_, _) => SizePreview();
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
    internal ContentControl Preview { get; } = new()
    {
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
    };

    internal void ShowPreview(Control content, UiLabel? summary = null)
    {
        var section = new InspectorSection(UiLanguage.Resource("ProjectPreview"), content, summary, previewExpanded)
        {
            Name = "InspectorPreview", Padding = new(8, 0, 8, 6), BorderThickness = new(0, 1, 0, 0)
        };
        section.ExpansionChanged += expanded => previewExpanded = expanded;
        Preview.Content = section;
        SizePreview();
    }

    private void SizePreview()
    {
        if (Preview.Content is InspectorSection { Body: { } content })
        {
            // Keep the property list usable in short docks and floating windows.
            content.MaxHeight = Math.Max(0, DockHost.Bounds.Height * .45 - 36);
        }
    }
}
