using static NanoVideo.Desktop.Workbench.WorkbenchPanel;
using static NanoVideo.Desktop.Workbench.LayoutNode;

namespace NanoVideo.Desktop.Workbench;

internal sealed record WorkbenchLayout(LayoutNode Main, DetachedLayout[] Floating)
{
    public static WorkbenchLayout Studio => new(
        Split(1, true,
            Split(.62, false,
                Group(.19, WorkbenchPanel.Assets, WorkbenchPanel.Library),
                Group(.60, Preview, WorkbenchPanel.Graph, Code),
                Group(.21, Properties)),
            Group(.38, WorkbenchPanel.Timeline, WorkbenchPanel.Console)), []);

    public static WorkbenchLayout Programming => new(
        Split(1, false,
            Split(.58, true, Group(.63, Code, WorkbenchPanel.Graph), Group(.37, WorkbenchPanel.Timeline, WorkbenchPanel.Console)),
            Split(.42, true, Group(.53, Preview), Group(.47, Properties, WorkbenchPanel.Assets, WorkbenchPanel.Library))), []);

    public static WorkbenchLayout Screening => new(
        Split(1, true, Group(.78, Preview), Group(.22, WorkbenchPanel.Timeline, WorkbenchPanel.Console, WorkbenchPanel.Assets, Properties, WorkbenchPanel.Graph, Code, WorkbenchPanel.Library)), []);

    public WorkbenchLayout MigrateInspector()
    {
        // Preserve the active tab. When both pages were active, prefer the existing Inspector dock.
        var nodes = Nodes(Main).Concat(Floating.SelectMany(item => Nodes(item.Content))).ToArray();
        if (!nodes.Any(node => node.Tabs.Contains(WorkbenchPanel.Effects)))
        {
            return this;
        }
        var keepProperties = nodes.Any(node => node.Tabs.Contains(Properties)) &&
            (!nodes.Any(node => node.Selected == WorkbenchPanel.Effects) || nodes.Any(node => node.Selected == Properties));
        var removed = keepProperties ? WorkbenchPanel.Effects : Properties;
        LayoutNode? Migrate(LayoutNode node)
        {
            if (node.Tabs.Length + node.Editors.Length > 0)
            {
                var tabs = node.Tabs.Where(tab => tab != removed)
                    .Select(tab => tab == WorkbenchPanel.Effects ? Properties : tab).ToArray();
                if (tabs.Length + node.Editors.Length == 0)
                {
                    return null;
                }
                var selected = node.Selected == WorkbenchPanel.Effects
                    ? tabs.Contains(Properties) ? Properties : tabs.Cast<WorkbenchPanel?>().FirstOrDefault()
                    : node.Selected;
                return node with { Tabs = tabs, Selected = selected };
            }
            var children = node.Children.Select(Migrate).OfType<LayoutNode>().ToArray();
            return children.Length switch
            {
                0 => null,
                1 => children[0] with { Share = node.Share },
                _ => node with { Children = children }
            };
        }

        var detached = Floating.Select(item =>
            Migrate(item.Content) is { } content ? item with { Content = content } : null).OfType<DetachedLayout>();
        return new(Migrate(Main) ?? new(), detached.ToArray());

        static IEnumerable<LayoutNode> Nodes(LayoutNode node) =>
            node.Children.SelectMany(Nodes).Prepend(node);
    }

    internal IEnumerable<string> EditorIds => Main.EditorIds.Concat(Floating.SelectMany(item => item.Content.EditorIds));

    internal WorkbenchLayout WithoutEditors()
    {
        if (!EditorIds.Any())
        {
            return this;
        }
        var none = new Dictionary<string, WorkbenchTool>();
        var windows = Floating.Select(window => window.Content.Resolve(none) is { } content
            ? window with { Content = content } : null).OfType<DetachedLayout>();
        return new(Main.Resolve(none) ?? new(), [.. windows]);
    }

    public bool IsValid()
    {
        var seen = new HashSet<WorkbenchPanel>();
        var editorIds = new HashSet<string>(StringComparer.Ordinal);
        return Main is not null && Main.IsValid(seen, editorIds) && Floating is not null
            && Floating.All(window => window is not null && window.IsValid(seen, editorIds));
    }
}
