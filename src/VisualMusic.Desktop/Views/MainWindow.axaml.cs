using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Views;

public sealed partial class MainWindow : Window
{
    private readonly WorkbenchLayoutStore store;
    private readonly WorkbenchShortcuts shortcuts = new();
    private readonly List<WorkbenchCommand> commands = [];
    private readonly Dictionary<string, MenuItem> groups = [];
    private readonly Dictionary<string, MenuItem> items = [];
    private readonly Dictionary<string, Button> quickButtons = [];
    private IReadOnlyDictionary<string, string>? overrides;
    internal IReadOnlyList<WorkbenchCommand> Commands => commands;
    private bool canSaveSession = true;

    public MainWindow()
    {
        InitializeComponent();
        store = CreateStore();
        var layout = WorkbenchLayout.Studio;
        try
        {
            layout = store.ReadSession();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            canSaveSession = false;
            ReportError(ex);
        }

        shortcuts.Attach(this);
        Workbench = new(this, layout, shortcuts.Attach);
        DockArea.Child = Workbench.Host;
        DataContextChanged += (_, _) =>
        {
            foreach (var tool in Workbench.Tools)
            {
                tool.Body.DataContext = DataContext;
            }
        };
        BuildPanelMenu();
        BuildLayoutMenu();
        RefreshLabels();
        UiLanguage.Changed += RefreshLabels;
        SizeChanged += (_, _) => QuickActions.IsVisible = Bounds.Width >= 980;
        _ = new TitleBarChrome(this, HeaderBar, TitleBar);
    }

    internal WorkbenchController Workbench { get; }

    public void SetPanel(WorkbenchPanel panel, Control content)
    {
        Workbench.SetPanel(panel, content);
    }

    public void ShowPanel(WorkbenchPanel panel)
    {
        Workbench.Show(panel);
    }

    public void AddMenuCommand(string menu, string header, ICommand command, KeyGesture? gesture = null)
    {
        var id = UiLanguage.Id(header);
        var groupId = UiLanguage.Id(menu);
        if (!groups.TryGetValue(groupId, out var group))
        {
            group = new() { Header = UiLanguage.Get(groupId) };
            MenuBar.Items.Insert(groups.Count, group);
            groups.Add(groupId, group);
        }

        gesture ??= id switch
        {
            "Play" => new(Key.Space),
            "Refresh" => new(Key.F5),
            _ => null
        };
        var action = new WorkbenchCommand(groupId, id, command, gesture);
        commands.Add(action);
        var icon = action.Icon;
        var item = new MenuItem
        {
            Header = action.Label, Command = command,
            Icon = icon is null ? null : WorkbenchIcon.Create(icon)
        };
        group.Items.Add(item);
        items.Add(id, item);
        if (icon is "Save" or "Undo" or "Redo" or "Export")
        {
            var export = icon == "Export";
            var button = new Button
            {
                Command = command,
                Content = new WorkbenchIcon { Kind = icon },
                Classes = { export ? "primary" : "tool" },
                Margin = export ? new Thickness(7, 0, 0, 0) : default
            };
            quickButtons[id] = button;
            QuickActions.Children.Add(button);
        }
        SetShortcuts(overrides);
    }

    internal void SetShortcuts(IReadOnlyDictionary<string, string>? bindings)
    {
        overrides = bindings;
        var active = ShortcutMap.Resolve(commands, bindings);
        shortcuts.Configure(commands, active);
        foreach (var action in commands)
        {
            var item = items[action.Id];
            item.Header = action.Label;
            item.InputGesture = active[action.Id];
            if (quickButtons.TryGetValue(action.Id, out var button))
            {
                if (action.Id == "Export")
                {
                    button.Content = WorkbenchIcon.Caption("Export", UiLanguage.Get("ExportLabel"));
                }
                ToolTip.SetTip(button, $"{action.Label.TrimEnd('…')}  {ShortcutMap.Display(item.InputGesture)}".Trim());
                Avalonia.Automation.AutomationProperties.SetName(button, action.Label);
            }
        }
    }

    private void RefreshLabels()
    {
        foreach (var (id, item) in groups)
        {
            item.Header = UiLanguage.Get(id);
        }
        PanelMenu.Header = UiLanguage.Get("View");
        LayoutMenu.Header = UiLanguage.Get("Layout");
        Workbench.RefreshLabels();
        foreach (var menu in new[] { PanelMenu, LayoutMenu })
        {
            RefreshItems(menu);
        }
        SetShortcuts(overrides);
    }

    private static void RefreshItems(MenuItem menu)
    {
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is string key)
            {
                item.Header = UiLanguage.Get(key);
                if (key != "PersonalLayouts")
                {
                    RefreshItems(item);
                }
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        UiLanguage.Changed -= RefreshLabels;
        if (canSaveSession)
        {
            try
            {
                store.SaveSession(Workbench.Capture());
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("无法保存窗口布局 {0}", UiLanguage.Translate(ex.Message));
            }
        }
        Workbench.Dispose();
        base.OnClosed(e);
    }

    private static WorkbenchLayoutStore CreateStore()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return new(null, 0);
        }

        var used = desktop.Windows.OfType<MainWindow>().Select(window => window.store.Slot).ToHashSet();
        var slot = 0;
        while (used.Contains(slot))
        {
            slot++;
        }
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VisualMusic", "Layouts");
        return new(directory, slot);
    }

    private void BuildPanelMenu()
    {
        foreach (var tool in Workbench.Tools)
        {
            var panel = tool.Panel;
            MenuItem show = new() { Header = tool.Title, Tag = "Panel." + panel, Command = new RelayCommand(() => ShowPanel(panel)) };
            PanelMenu.Items.Add(show);
        }

        PanelMenu.Items.Add(new Separator());
        MenuItem hide = new() { Tag = "Hide" };
        MenuItem detach = new() { Tag = "Float" };
        MenuItem restore = new() { Tag = "Dock" };
        foreach (var tool in Workbench.Tools)
        {
            var panel = tool.Panel;
            AddAction(hide, "Panel." + panel, () => Workbench.Hide(panel));
            AddAction(detach, "Panel." + panel, () => Workbench.Float(panel));
            AddAction(restore, "Panel." + panel, () => Workbench.Dock(panel));
        }
        PanelMenu.Items.Add(hide);
        PanelMenu.Items.Add(detach);
        PanelMenu.Items.Add(restore);
        PanelMenu.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, PanelMenu))
            {
                return;
            }
            var index = 0;
            foreach (var tool in Workbench.Tools)
            {
                var visible = Workbench.IsVisible(tool.Panel);
                var floating = Workbench.IsFloating(tool.Panel);
                ((MenuItem)hide.Items[index]!).IsEnabled = visible;
                ((MenuItem)detach.Items[index]!).IsEnabled = !floating;
                ((MenuItem)restore.Items[index]!).IsEnabled = floating;
                ((MenuItem)PanelMenu.Items[index]!).Icon = visible ? WorkbenchIcon.Create("Check", 15, "#73D8C1") : null;
                index++;
            }
        };
    }

    private void BuildLayoutMenu()
    {
        AddAction(LayoutMenu, "创作", () => Workbench.Apply(WorkbenchLayout.Studio));
        AddAction(LayoutMenu, "编程", () => Workbench.Apply(WorkbenchLayout.Programming));
        AddAction(LayoutMenu, "预览", () => Workbench.Apply(WorkbenchLayout.Screening));
        LayoutMenu.Items.Add(new Separator());
        AddAction(LayoutMenu, "另存布局…", () => OpenDialog(UiLanguage.Get("NameLayout"), null, name => store.SaveAs(name, Workbench.Capture())));
        MenuItem personal = new() { Tag = "PersonalLayouts" };
        LayoutMenu.Items.Add(personal);
        LayoutMenu.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.Source, LayoutMenu))
            {
                PopulatePresets(personal);
            }
        };
        AddAction(LayoutMenu, "恢复默认布局", () =>
        {
            Workbench.Apply(WorkbenchLayout.Studio);
            canSaveSession = true;
            LayoutStatus.IsVisible = false;
        });
    }

    private void PopulatePresets(MenuItem personal)
    {
        personal.Items.Clear();
        try
        {
            foreach (var (name, layout) in store.Presets.OrderBy(pair => pair.Key, StringComparer.CurrentCulture))
            {
                MenuItem item = new() { Header = name };
                AddAction(item, "应用", () => Workbench.Apply(layout));
                AddAction(item, "更新…", () => OpenDialog(UiLanguage.Format("ConfirmUpdate", name), null,
                    _ => store.Update(name, Workbench.Capture()), true));
                AddAction(item, "重命名…", () => OpenDialog(UiLanguage.Get("RenameLayout"), name, value => store.Rename(name, value)));
                AddAction(item, "删除…", () => OpenDialog(UiLanguage.Format("ConfirmDelete", name), null, _ => store.Delete(name), true));
                personal.Items.Add(item);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ReportError(ex);
        }
        personal.IsEnabled = personal.Items.Count > 0;
    }

    private void OpenDialog(string title, string? initial, Action<string> accept, bool confirm = false)
    {
        LayoutNameDialog dialog = new(title, initial, accept, confirm);
        _ = dialog.ShowDialog(this);
    }

    private void ReportError(Exception ex)
    {
        LayoutStatus.Text = UiLanguage.Translate(ex.Message);
        LayoutStatus.IsVisible = true;
        ToolTip.SetTip(LayoutStatus, UiLanguage.Translate(ex.Message));
    }

    private static void AddAction(MenuItem menu, string header, Action action)
    {
        menu.Items.Add(new MenuItem { Tag = UiLanguage.Id(header), Header = UiLanguage.Translate(header), Command = new RelayCommand(action) });
    }
}
