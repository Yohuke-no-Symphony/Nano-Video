using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Views;

public sealed partial class MainWindow
{
    private readonly List<(ItemsControl Parent, Control Child)> scriptEntries = [];
    private readonly Dictionary<WorkbenchCommand, MenuItem> scriptShortcuts = [];

    internal void SetScriptMenus(IEnumerable<(string Root, Control[] Children)> sections)
    {
        foreach (var (parent, child) in scriptEntries)
        {
            parent.Items.Remove(child);
        }
        scriptEntries.Clear();
        scriptShortcuts.Clear();
        foreach (var (root, children) in sections)
        {
            var parent = root switch
            {
                "Window" or "View" => PanelMenu,
                "Layout" => LayoutMenu,
                _ => groups.GetValueOrDefault(root)
            };
            if (parent is null)
            {
                parent = new MenuItem { Header = root };
                MenuBar.Items.Insert(MenuBar.Items.IndexOf(PanelMenu), parent);
                scriptEntries.Add((MenuBar, parent));
            }
            else if (parent.Items.Count > 0)
            {
                var separator = new Separator();
                parent.Items.Add(separator);
                scriptEntries.Add((parent, separator));
            }
            foreach (var child in children)
            {
                parent.Items.Add(child);
                scriptEntries.Add((parent, child));
                Collect(child);
            }
        }
        SetShortcuts(overrides);

        void Collect(Control child)
        {
            if (child is not MenuItem item)
            {
                return;
            }
            if (item is { Command: { } command, InputGesture: { } gesture, Tag: string path })
            {
                scriptShortcuts.Add(new("Code", "MenuItem/" + path, command, gesture), item);
            }
            foreach (var nested in item.Items.OfType<Control>())
            {
                Collect(nested);
            }
        }
    }
}
