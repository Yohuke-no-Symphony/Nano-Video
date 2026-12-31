using Avalonia.Controls;
using Dock.Controls.DeferredContentControl;
using Dock.Model.Mvvm.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed class WorkbenchTool : Tool, IDeferredContentPresentation
{
    private readonly ToolLayout layout = new();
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
            DockHost.SizeChanged += (_, _) => SizePreview();
        }
    }

    public WorkbenchPanel Panel { get; }
    internal string? EditorGroup { get; init; }
    internal string? EditorId { get; private set; }
    internal Func<bool>? AcceptClose { get; private set; }
    internal Action? Closed { get; private set; }
    public bool IsPinnedInspector { get; init; }
    public bool DeferContentPresentation => false;
    internal ContentControl Footer => layout.Footer;
    public Border DockHost => layout;
    public ContentControl Body => layout.Body;
    internal ContentControl Preview => layout.Preview;

    internal void SetEditor(string id, string title, Control content, Func<bool>? canClose, Action? closed)
    {
        EditorId = id;
        AcceptClose = canClose;
        Closed = closed;
        Id = "editor:" + id;
        Title = title;
        Body.Content = content;
    }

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
