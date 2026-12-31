using Avalonia;
using Avalonia.Controls;
using Dock.Model.Core;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class WorkbenchController
{
    private readonly List<WorkbenchTool> inspectors = [];

    internal event Action? InspectorLayoutChanged;
    internal event Action<WorkbenchTool>? InspectorClosed;
    internal IReadOnlyList<WorkbenchTool> Inspectors => inspectors;

    internal WorkbenchTool PinInspector(string title, Control content)
    {
        var tool = new WorkbenchTool(WorkbenchPanel.Properties)
        {
            Id = Guid.NewGuid().ToString("N"), Title = title, IsPinnedInspector = true
        };
        tool.Body.Content = content;
        AttachInspector(tool);
        return tool;
    }

    private void AttachInspector(WorkbenchTool tool)
    {
        inspectors.Add(tool);
        var tabs = tools[WorkbenchPanel.Properties].Owner as IDock ?? ReturnTarget(WorkbenchPanel.Properties);
        factory.AddDockable(tabs, tool);
        var offset = 22 * (inspectors.Count - 1);
        var start = owner.PointToScreen(new(Math.Max(0, owner.ClientSize.Width - 720 - offset), 78 + offset));
        var bounds = Fit(new(LayoutNode.Group(1, WorkbenchPanel.Properties), start.X, start.Y, 340, 606, owner.RenderScaling));
        factory.SplitToWindow(tabs, tool, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    internal void CloseInspector(WorkbenchTool tool)
    {
        if (inspectors.Contains(tool))
        {
            factory.RemoveDockable(tool, true);
            ForgetInspector(tool);
            CloseEmptyWindows();
        }
    }

    private void ToolClosed(IDockable? dockable)
    {
        if (dockable is WorkbenchTool tool)
        {
            if (tool.EditorId is not null)
            {
                ForgetEditor(tool);
            }
            else if (tool.IsPinnedInspector)
            {
                ForgetInspector(tool);
            }
            else if (tool.Panel is WorkbenchPanel.Styles or WorkbenchPanel.Properties)
            {
                InspectorLayoutChanged?.Invoke();
            }
        }
    }

    private void ForgetInspector(WorkbenchTool tool)
    {
        if (!inspectors.Remove(tool))
        {
            return;
        }
        root.HiddenDockables?.Remove(tool);
        foreach (var window in root.Windows ?? [])
        {
            window.Layout?.HiddenDockables?.Remove(tool);
        }
        tool.Footer.Content = null;
        tool.Preview.Content = null;
        tool.Body.Content = null;
        InspectorClosed?.Invoke(tool);
    }
}
