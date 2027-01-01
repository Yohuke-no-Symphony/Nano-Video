using Avalonia.Controls.Templates;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;

namespace NanoVideo.Desktop.Workbench;

internal sealed class WorkbenchFactory : Factory
{
    private readonly Dictionary<WorkbenchPanel, WorkbenchTool> tools;

    public WorkbenchFactory(Dictionary<WorkbenchPanel, WorkbenchTool> tools, Func<IHostWindow> createHost)
    {
        this.tools = tools;
        HideToolsOnClose = true;
        HostWindowLocator = new Dictionary<string, Func<IHostWindow?>> { [nameof(IDockWindow)] = createHost };
    }

    internal IReadOnlyDictionary<string, WorkbenchTool> Editors { get; init; } = new Dictionary<string, WorkbenchTool>();

    public override IToolDock CreateToolDock()
    {
        var tabs = base.CreateToolDock();
        tabs.CanCloseLastDockable = true;
        tabs.CanPin = false;
        tabs.IsCollapsable = true;
        return tabs;
    }

    internal IToolDock CreateToolbarDock()
    {
        var tabs = CreateToolDock();
        // Reserve the dock title and one row of layer actions at the minimum window height.
        tabs.MinHeight = 68;
        return tabs;
    }

    public DockControl CreateHost()
    {
        DockControl host = new()
        {
            Factory = this,
            InitializeFactory = false,
            InitializeLayout = false
        };
        host.DataTemplates.Add(new FuncDataTemplate<WorkbenchTool>((tool, _) => tool.DockHost));
        return host;
    }

    public IRootDock CreateRoot(LayoutNode node)
    {
        var root = CreateRootDock();
        root.Id = Guid.NewGuid().ToString("N");
        root.IsCollapsable = false;
        root.VisibleDockables = CreateList<IDockable>(Build(node));
        root.ActiveDockable = root.VisibleDockables[0];
        root.HiddenDockables = CreateList<IDockable>();
        root.Windows = CreateList<IDockWindow>();
        return root;
    }

    private IDock Build(LayoutNode node)
    {
        IDock result;
        if (node.Children.Length == 0)
        {
            var tabs = node.Tabs is [WorkbenchPanel.Toolbar] ? CreateToolbarDock() : CreateToolDock();
            tabs.VisibleDockables = CreateList<IDockable>(node.Tabs.Select(panel => (IDockable)tools[panel]).ToArray());
            foreach (var tab in node.Editors.OrderBy(item => item.Index))
            {
                tabs.VisibleDockables.Insert(Math.Min(tab.Index, tabs.VisibleDockables.Count), Editors[tab.Id]);
                if (tab.Active)
                {
                    tabs.ActiveDockable = Editors[tab.Id];
                }
            }
            tabs.ActiveDockable ??= node.Selected is { } selected ? tools[selected] : tabs.VisibleDockables.FirstOrDefault();
            result = tabs;
        }
        else
        {
            var split = CreateProportionalDock();
            split.Orientation = node.Vertical ? Orientation.Vertical : Orientation.Horizontal;
            split.VisibleDockables = CreateList<IDockable>();
            foreach (var child in node.Children)
            {
                if (split.VisibleDockables.Count > 0)
                {
                    var separator = CreateProportionalDockSplitter();
                    separator.CanResize = true;
                    separator.ResizePreview = true;
                    split.VisibleDockables.Add(separator);
                }
                split.VisibleDockables.Add(Build(child));
            }
            result = split;
        }

        result.Id = Guid.NewGuid().ToString("N");
        result.Proportion = node.Share;
        return result;
    }

    public static LayoutNode Capture(IDock dock)
    {
        var share = double.IsFinite(dock.Proportion) && dock.Proportion > 0 ? dock.Proportion : 1;
        if (dock is IToolDock)
        {
            var visible = (dock.VisibleDockables ?? []).OfType<WorkbenchTool>().Where(tool => !tool.IsPinnedInspector).ToArray();
            var tabs = visible.Where(tool => tool.EditorId is null).Select(tool => tool.Panel).ToArray();
            return new()
            {
                Share = share,
                Tabs = tabs,
                Editors = visible.Select((tool, index) => tool.EditorId is { } id
                    ? new EditorTab(id, index, dock.ActiveDockable == tool) : null).OfType<EditorTab>().ToArray(),
                Selected = dock.ActiveDockable is WorkbenchTool { EditorId: null } active && tabs.Contains(active.Panel) ? active.Panel : null
            };
        }

        var children = (dock.VisibleDockables ?? []).OfType<IDock>().Select(Capture)
            .Where(node => node.Tabs.Length + node.Editors.Length + node.Children.Length > 0).ToArray();
        if (children.Length == 1)
        {
            return children[0] with { Share = share };
        }
        return LayoutNode.Split(share, dock is IProportionalDock { Orientation: Orientation.Vertical }, children);
    }

    public static IEnumerable<IDockable> All(IDockable item)
    {
        yield return item;
        if (item is IDock dock)
        {
            foreach (var descendant in (dock.VisibleDockables ?? []).SelectMany(All))
            {
                yield return descendant;
            }
        }
    }
}
