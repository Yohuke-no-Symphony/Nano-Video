using Avalonia;
using Avalonia.Controls;
using Dock.Model.Core;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class WorkbenchController
{
    private readonly Dictionary<string, WorkbenchTool> editors = new(StringComparer.Ordinal);
    private WorkbenchLayout? requestedLayout;

    internal IReadOnlyDictionary<string, WorkbenchTool> Editors => editors;
    internal event Action<WorkbenchTool>? EditorOpened;
    internal IEnumerable<string> SavedEditors => requestedLayout?.EditorIds ?? [];

    internal void SetEditorLayout(WorkbenchLayout? layout) => requestedLayout = layout;

    public Control OpenEditor(string id, string title, Func<Control> factory, Func<bool>? canClose = null,
        Action? closed = null, string? group = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!editors.TryGetValue(id, out var tool))
        {
            var content = factory();
            var existing = string.IsNullOrWhiteSpace(group) ? null :
                editors.Values.FirstOrDefault(candidate => candidate.EditorGroup == group);
            if (existing is not null)
            {
                // The group owns its inactive sessions. Switching the dock content does not close them.
                editors.Remove(existing.EditorId!);
            }
            tool = existing ?? new WorkbenchTool(WorkbenchPanel.Graph) { EditorGroup = group };
            editors.Add(id, tool);
            tool.SetEditor(id, title, content, canClose, closed);
            if (existing is null)
            {
                tool.DockHost.ContextMenu = new ContextMenu
                {
                    Items =
                    {
                        WorkbenchMenu.Item("Float", UiLanguage.Get("Float"), () => FloatEditor(tool.EditorId!)),
                        WorkbenchMenu.Item("Dock", UiLanguage.Get("Dock"), () => DockEditor(tool.EditorId!)),
                        WorkbenchMenu.Item("Close", UiLanguage.Get("Close"), () => CloseEditor(tool.EditorId!))
                    }
                };
                EditorOpened?.Invoke(tool);
                AttachEditor(tool);
            }
        }
        this.factory.SetActiveDockable(tool);
        if (tool.Owner is IDock tabs)
        {
            this.factory.SetFocusedDockable(tabs, tool);
        }
        var window = TopLevel.GetTopLevel(tool.Body) as Window;
        if (window is FloatingWorkbenchWindow host)
        {
            host.ShowTitle(tool);
        }
        window?.Activate();
        return (Control)tool.Body.Content!;
    }

    private void AttachEditor(WorkbenchTool tool)
    {
        var target = tools[WorkbenchPanel.Preview].Owner as IDock ?? ReturnTarget(WorkbenchPanel.Graph);
        // Dock selects the preceding tab when an editor is floated or removed. Keep its originating view adjacent.
        var origin = target.ActiveDockable is { } active ? target.VisibleDockables?.IndexOf(active) ?? -1 : -1;
        if (origin >= 0)
        {
            factory.InsertDockable(target, tool, origin + 1);
        }
        else
        {
            factory.AddDockable(target, tool);
        }
    }

    public void FloatEditor(string id)
    {
        var tool = editors[id];
        if (tool.Owner is not IDock dock || !WorkbenchFactory.All(root).Contains(tool))
        {
            return;
        }
        var origin = dock.ActiveDockable == tool && dock.VisibleDockables?.IndexOf(tool) is > 0 and var index
            ? dock.VisibleDockables[index - 1] : dock.ActiveDockable;
        var width = Math.Max(360, owner.ClientSize.Width * .52);
        var height = Math.Max(260, owner.ClientSize.Height * .56);
        var point = owner.PointToScreen(new((owner.ClientSize.Width - width) / 2, (owner.ClientSize.Height - height) / 2));
        var bounds = Fit(new(new(), point.X, point.Y, width, height, owner.RenderScaling));
        factory.SplitToWindow(dock, tool, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        if (origin is not null && dock.VisibleDockables?.Contains(origin) == true)
        {
            dock.ActiveDockable = origin;
        }
    }

    public void DockEditor(string id)
    {
        var tool = editors[id];
        if (!WorkbenchFactory.All(root).Contains(tool))
        {
            factory.RemoveDockable(tool, true);
            CloseEmptyWindows();
            AttachEditor(tool);
        }
        factory.SetActiveDockable(tool);
    }

    public bool CloseEditor(string id, bool force = false)
    {
        if (!editors.TryGetValue(id, out var tool) || !force && tool.AcceptClose?.Invoke() == false)
        {
            return false;
        }
        factory.RemoveDockable(tool, true);
        ForgetEditor(tool);
        CloseEmptyWindows();
        return true;
    }

    private void ForgetEditor(WorkbenchTool tool)
    {
        if (tool.EditorId is not { } id || !editors.Remove(id))
        {
            return;
        }
        root.HiddenDockables?.Remove(tool);
        foreach (var window in root.Windows ?? [])
        {
            window.Layout?.HiddenDockables?.Remove(tool);
        }
        tool.Body.Content = null;
        tool.Closed?.Invoke();
    }

    internal void RestoreEditors()
    {
        if (requestedLayout is { } layout && layout.EditorIds.Any(editors.ContainsKey))
        {
            Apply(layout);
        }
    }
}
