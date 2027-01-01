using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Workbench;

// The navigation tree and the search results target the same live pages so switching keeps drafts intact.
internal sealed class SettingsNavigation
{
    private readonly TreeView tree;
    private readonly TabControl pages;
    private readonly Dictionary<TreeViewItem, (TabItem Page, Control? Target)> links = [];
    private readonly Dictionary<string, TreeViewItem> nodes = [];
    private bool navigating;

    public SettingsNavigation(TreeView tree, TabControl pages)
    {
        this.tree = tree;
        this.pages = pages;
        tree.SelectionChanged += (_, _) =>
        {
            if (tree.SelectedItem is not TreeViewItem entry || navigating)
            {
                return;
            }
            entry.IsExpanded = true;
            if (links.TryGetValue(entry, out var link))
            {
                navigating = true;
                pages.SelectedItem = link.Page;
                navigating = false;
                if (link.Target is { } target)
                {
                    Dispatcher.UIThread.Post(() => target.BringIntoView(), DispatcherPriority.Loaded);
                }
            }
        };
        pages.SelectionChanged += (_, e) =>
        {
            if (e.Source == pages && !navigating && pages.SelectedItem is TabItem current)
            {
                Select(current);
            }
        };
    }

    public void Add(TabItem page, string path, Control? target = null, bool literal = false)
    {
        var parent = (TreeViewItem?)null;
        var fullPath = "";
        foreach (var key in path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            fullPath += "/" + key;
            if (!nodes.TryGetValue(fullPath, out var item))
            {
                item = new TreeViewItem { IsExpanded = parent is null };
                if (literal || key == "MCP")
                {
                    item.Header = key;
                }
                else
                {
                    UiLanguage.Resource(key).Bind(item, HeaderedItemsControl.HeaderProperty);
                }
                nodes.Add(fullPath, item);
                (parent?.Items ?? tree.Items).Add(item);
            }
            parent = item;
        }
        if (parent is not null)
        {
            links.TryAdd(parent, (page, target));
        }
    }

    public void Select(TabItem page, Control? target = null)
    {
        var entry = links.FirstOrDefault(item => item.Value == (page, target)).Key;
        entry ??= links.FirstOrDefault(item => item.Value.Page == page).Key;
        if (entry is null)
        {
            return;
        }
        for (var parent = entry.Parent as TreeViewItem; parent is not null; parent = parent.Parent as TreeViewItem)
        {
            parent.IsExpanded = true;
        }
        navigating = true;
        tree.SelectedItem = entry;
        navigating = false;
    }

    public void Clear()
    {
        links.Clear();
        nodes.Clear();
        tree.Items.Clear();
    }
}
