using Avalonia;
using Avalonia.Controls;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class WorkbenchController : IDisposable
{
    private readonly Window owner;
    private readonly Action<Window>? register;
    private readonly WorkbenchFactory factory;
    private readonly Dictionary<WorkbenchPanel, WorkbenchTool> tools =
        Enum.GetValues<WorkbenchPanel>().Where(panel => panel != WorkbenchPanel.Effects)
            .ToDictionary(panel => panel, panel => new WorkbenchTool(panel));
    private readonly List<FloatingWorkbenchWindow> floating = [];
    private readonly Dictionary<WorkbenchPanel, IToolDock> originalTabs = [];
    private IRootDock root = null!;

    public WorkbenchController(Window owner, WorkbenchLayout initial, Action<Window>? register = null)
    {
        this.owner = owner;
        this.register = register;
        factory = new(tools, CreateWindow) { Editors = editors };
        factory.DockableClosing += (_, e) =>
        {
            if (e.Dockable is WorkbenchTool tool && tool.AcceptClose?.Invoke() == false)
            {
                e.Cancel = true;
            }
        };
        factory.ActiveDockableChanged += (_, e) =>
        {
            if (e.HostWindow is FloatingWorkbenchWindow host && e.Dockable is WorkbenchTool active)
            {
                host.ShowTitle(active);
            }
        };
        factory.DockableHidden += (_, e) => ToolClosed(e.Dockable);
        factory.DockableClosed += (_, e) => ToolClosed(e.Dockable);
        Host = factory.CreateHost();
        owner.Opened += OwnerOpened;
        Apply(initial);
    }

    public DockControl Host { get; }

    public IEnumerable<WorkbenchTool> Tools => tools.Values;

    public void RefreshLabels()
    {
        foreach (var tool in Tools)
        {
            tool.Title = UiLanguage.Get("Panel." + tool.Panel);
        }
        foreach (var window in floating)
        {
            window.ShowTitle();
        }
    }

    public bool IsVisible(WorkbenchPanel panel)
    {
        return tools.ContainsKey(panel) && (WorkbenchFactory.All(root).Contains(tools[panel]) || IsFloating(panel));
    }

    public bool IsFloating(WorkbenchPanel panel)
    {
        return tools.ContainsKey(panel) && FloatingRoot(panel) is not null;
    }

    public void SetPanel(WorkbenchPanel panel, Control content)
    {
        tools[panel].Body.Content = content;
    }

    public void Show(WorkbenchPanel panel) => Show(panel, focus: true);

    internal void Show(WorkbenchPanel panel, bool focus)
    {
        var tool = tools[panel];
        var adding = !IsVisible(panel);
        if (adding)
        {
            root.HiddenDockables?.Remove(tool);
            foreach (var window in root.Windows ?? [])
            {
                window.Layout?.HiddenDockables?.Remove(tool);
            }
            tool.OriginalOwner = null;
            var target = ReturnTarget(panel);
            if (panel == WorkbenchPanel.Source && !originalTabs.ContainsKey(panel) &&
                target.VisibleDockables?.Contains(tools[WorkbenchPanel.Preview]) == true &&
                (target.ActiveDockable as WorkbenchTool)?.Body.Bounds.Width >= 740)
            {
                var source = factory.CreateToolDock();
                source.VisibleDockables = factory.CreateList<IDockable>(tool);
                source.ActiveDockable = tool;
                factory.SplitToDock(target, source, DockOperation.Left);
                factory.SetActiveDockable(tools[WorkbenchPanel.Preview]);
            }
            else if (panel == WorkbenchPanel.Toolbar && target != originalTabs.GetValueOrDefault(panel) &&
                     target.VisibleDockables?.Contains(tools[WorkbenchPanel.Assets]) == true &&
                     target.VisibleDockables.All(item => item is WorkbenchTool { Panel: WorkbenchPanel.Assets or WorkbenchPanel.Library }))
            {
                var toolbar = factory.CreateToolbarDock();
                toolbar.VisibleDockables = factory.CreateList<IDockable>(tool);
                toolbar.ActiveDockable = tool;
                factory.SplitToDock(target, toolbar, DockOperation.Bottom);
                target.Proportion = 1 - WorkbenchLayout.TOOLBAR_SHARE;
                toolbar.Proportion = WorkbenchLayout.TOOLBAR_SHARE;
            }
            else
            {
                factory.AddDockable(target, tool);
            }
        }
        factory.SetActiveDockable(tool);
        if (focus && tool.Owner is IDock tabs)
        {
            factory.SetFocusedDockable(tabs, tool);
        }
        if (focus && FloatingRoot(panel)?.Window?.Host is Window windowHost)
        {
            windowHost.Activate();
        }
        if (adding && panel is WorkbenchPanel.Styles or WorkbenchPanel.Properties)
        {
            InspectorLayoutChanged?.Invoke();
        }
    }

    public void Hide(WorkbenchPanel panel)
    {
        if (!IsVisible(panel))
        {
            return;
        }
        RememberTabs(panel);
        factory.HideDockable(tools[panel]);
        CloseEmptyWindows();
    }

    public void SelectInspector(WorkbenchPanel panel)
    {
        var tool = tools[panel];
        if (tool.Owner is IToolDock { ActiveDockable: WorkbenchTool active } tabs &&
            active.Panel is WorkbenchPanel.Properties or WorkbenchPanel.Styles &&
            active != tool && tabs.VisibleDockables?.Contains(tool) == true)
        {
            factory.SetActiveDockable(tool);
        }
    }

    public void Float(WorkbenchPanel panel)
    {
        Show(panel);
        if (IsFloating(panel) || tools[panel].Owner is not IDock dock)
        {
            return;
        }

        RememberTabs(panel);
        var width = Math.Max(360, owner.ClientSize.Width * .52);
        var height = Math.Max(260, owner.ClientSize.Height * .56);
        var position = owner.PointToScreen(new((owner.ClientSize.Width - width) / 2, (owner.ClientSize.Height - height) / 2));
        var bounds = Fit(new(LayoutNode.Group(1, panel), position.X, position.Y, width, height, owner.RenderScaling));
        factory.SplitToWindow(dock, tools[panel], bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    public void Dock(WorkbenchPanel panel)
    {
        if (IsFloating(panel))
        {
            factory.RemoveDockable(tools[panel], true);
            CloseEmptyWindows();
        }
        Show(panel);
    }

    public void Apply(WorkbenchLayout layout)
    {
        if (!layout.IsValid())
        {
            throw new InvalidDataException(UiLanguage.Get("InvalidLayoutPanels"));
        }

        requestedLayout = layout = layout.MigrateInspector();
        var pinned = inspectors.ToArray();
        inspectors.Clear();
        ReleaseLayout();
        root = factory.CreateRoot(layout.Main.Resolve(editors) ?? new());
        foreach (var item in layout.Floating)
        {
            if (item.Content.Resolve(editors) is not { } content)
            {
                continue;
            }
            var bounds = Fit(item);
            var window = factory.CreateDockWindow();
            window.Layout = factory.CreateRoot(content);
            window.Layout.Window = window;
            window.Title = WorkbenchFactory.All(window.Layout).OfType<WorkbenchTool>().FirstOrDefault()?.Title ?? "NanoVideo";
            window.X = bounds.X;
            window.Y = bounds.Y;
            window.Width = bounds.Width;
            window.Height = bounds.Height;
            root.Windows!.Add(window);
        }
        factory.InitDockable(root, null);
        Host.Layout = root;
        if (owner.IsVisible)
        {
            PresentFloating();
        }
        foreach (var tool in editors.Values.Where(tool => tool.Owner is null))
        {
            AttachEditor(tool);
        }
        foreach (var inspector in pinned)
        {
            AttachInspector(inspector);
        }
        InspectorLayoutChanged?.Invoke();
    }

    public WorkbenchLayout Capture()
    {
        List<DetachedLayout> detached = [];
        foreach (var window in root.Windows ?? [])
        {
            if (window.Layout is not { } layout || !WorkbenchFactory.All(layout).OfType<WorkbenchTool>().Any(tool => !tool.IsPinnedInspector))
            {
                continue;
            }
            var host = window.Host as Window;
            if (host?.IsVisible == true)
            {
                window.Save();
            }
            detached.Add(new(WorkbenchFactory.Capture(layout), window.X, window.Y, window.Width, window.Height,
                host?.RenderScaling ?? owner.RenderScaling));
        }
        return new(WorkbenchFactory.Capture(root), detached.ToArray());
    }

    public void Dispose()
    {
        owner.Opened -= OwnerOpened;
        foreach (var tool in editors.Values.ToArray())
        {
            ForgetEditor(tool);
        }
        foreach (var inspector in inspectors.ToArray())
        {
            ForgetInspector(inspector);
        }
        ReleaseLayout();
    }

    private void ReleaseLayout()
    {
        Host.Layout = null;
        foreach (var host in floating.ToArray())
        {
            host.Close();
        }
        originalTabs.Clear();
        foreach (var tool in tools.Values.Concat(editors.Values))
        {
            tool.OriginalOwner = null;
            tool.Owner = null;
        }
    }

    private void RememberTabs(WorkbenchPanel panel)
    {
        if (!IsFloating(panel) && tools[panel].Owner is IToolDock tabs)
        {
            originalTabs[panel] = tabs;
        }
    }

    private IToolDock ReturnTarget(WorkbenchPanel panel)
    {
        var tabs = WorkbenchFactory.All(root).OfType<IToolDock>().ToArray();
        if (originalTabs.TryGetValue(panel, out var previous) && tabs.Contains(previous))
        {
            return previous;
        }

        var companion = panel switch
        {
            WorkbenchPanel.Console => WorkbenchPanel.Timeline,
            WorkbenchPanel.Source => WorkbenchPanel.Preview,
            WorkbenchPanel.Toolbar => WorkbenchPanel.Assets,
            WorkbenchPanel.Styles => WorkbenchPanel.Properties,
            WorkbenchPanel.Properties => WorkbenchPanel.Styles,
            _ => WorkbenchPanel.Graph
        };
        var target = tabs.FirstOrDefault(group => group.VisibleDockables?.Contains(tools[companion]) == true)
            ?? tabs.FirstOrDefault();
        if (target is not null)
        {
            return target;
        }

        var group = factory.CreateToolDock();
        group.VisibleDockables = factory.CreateList<IDockable>();
        factory.AddDockable(root, group);
        root.ActiveDockable = group;
        return group;
    }

    private IRootDock? FloatingRoot(WorkbenchPanel panel)
    {
        return (root.Windows ?? []).Select(window => window.Layout)
            .FirstOrDefault(layout => layout is not null && WorkbenchFactory.All(layout).Contains(tools[panel]));
    }

    private DetachedLayout Fit(DetachedLayout window)
    {
        return window.Fit(owner.Screens.All.Select(screen => (screen.WorkingArea, screen.Scaling)));
    }

    private void OwnerOpened(object? sender, EventArgs e)
    {
        PresentFloating();
    }

    private void PresentFloating()
    {
        foreach (var window in root.Windows ?? [])
        {
            if (window.Host is not Window { IsVisible: true })
            {
                window.Present(false);
            }
        }
    }

    private FloatingWorkbenchWindow CreateWindow()
    {
        FloatingWorkbenchWindow host = new(factory, OnFloatingClosing);
        register?.Invoke(host);
        floating.Add(host);
        host.Closed += (_, _) => floating.Remove(host);
        return host;
    }

    private void CloseEmptyWindows()
    {
        foreach (var host in floating.ToArray())
        {
            if (host.Window?.Layout is not { } layout || !WorkbenchFactory.All(layout).OfType<WorkbenchTool>().Any())
            {
                host.Close();
            }
        }
    }

    private bool OnFloatingClosing(FloatingWorkbenchWindow host)
    {
        if (host.Window is not { } model)
        {
            return true;
        }
        var inspectorChanged = false;
        if (model.Layout is { } layout)
        {
            var closing = WorkbenchFactory.All(layout).OfType<WorkbenchTool>().ToArray();
            if (Host.Layout is not null && closing.Any(tool => tool.AcceptClose?.Invoke() == false))
            {
                return false;
            }
            foreach (var tool in closing)
            {
                inspectorChanged |= tool.Panel == WorkbenchPanel.Styles;
                if (tool.Owner is IDock dock)
                {
                    dock.VisibleDockables?.Remove(tool);
                }
                tool.Owner = null;
                tool.OriginalOwner = null;
                ForgetInspector(tool);
                if (Host.Layout is not null)
                {
                    ForgetEditor(tool);
                }
            }
        }
        root.Windows?.Remove(model);
        if (inspectorChanged && Host.Layout is not null)
        {
            InspectorLayoutChanged?.Invoke();
        }
        return true;
    }
}
