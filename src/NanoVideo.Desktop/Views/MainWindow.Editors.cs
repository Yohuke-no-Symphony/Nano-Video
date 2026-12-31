using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Views;

public sealed partial class MainWindow
{
    private MenuItem? editorMenu;

    internal void SetEditorMenu(IEnumerable<(string Path, Action Focus, Action? Create)> commands)
    {
        if (editorMenu is null)
        {
            editorMenu = MenuEntry("EditorWindowTools", "Code");
            PanelMenu.Items.Add(editorMenu);
        }
        editorMenu.Items.Clear();
        foreach (var item in commands.OrderBy(command => command.Path))
        {
            var parent = editorMenu;
            var parts = item.Path.Split('/');
            foreach (var part in parts.SkipLast(1))
            {
                var group = parent.Items.OfType<MenuItem>().FirstOrDefault(menu => Equals(menu.Header, part) && menu.Command is null);
                if (group is null)
                {
                    group = WorkbenchMenu.Item("Folder", part);
                    parent.Items.Add(group);
                }
                parent = group;
            }
            parent.Items.Add(WorkbenchMenu.Item("Code", parts[^1], item.Focus));
            if (item.Create is not null)
            {
                parent.Items.Add(WorkbenchMenu.Item("Add", $"{parts[^1]} · {UiLanguage.Get("EditorWindowCreate")}", item.Create));
            }
        }
        editorMenu.IsVisible = editorMenu.Items.Count > 0;
    }
}
