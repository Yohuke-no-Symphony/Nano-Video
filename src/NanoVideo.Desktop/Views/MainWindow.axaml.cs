using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Views;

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

    public void AddMenuCommand(string groupId, string id, ICommand command, KeyGesture? gesture = null)
    {
        if (!groups.TryGetValue(groupId, out var group))
        {
            group = new() { Header = UiLanguage.Get(groupId) };
            var index = groupId == "Help" ? MenuBar.Items.Count : MenuBar.Items.IndexOf(PanelMenu);
            MenuBar.Items.Insert(index, group);
            groups.Add(groupId, group);
        }

        gesture ??= id switch
        {
            "Play" => new(Key.Space),
            "Refresh" => new(Key.R, ShortcutMap.PrimaryModifier),
            _ => null
        };
        var action = new WorkbenchCommand(groupId, id, command, gesture);
        commands.Add(action);
        var icon = action.Icon;
        var item = new MenuItem
        {
            Header = action.Label, Command = command,
            Icon = icon is null ? null : WorkbenchMenu.Icon(icon)
        };
        if (action.StartsSection && group.Items.Count > 0)
        {
            group.Items.Add(new Separator());
        }
        group.Items.Add(item);
        items.Add(id, item);
        if (id is "Save" or "Undo" or "Redo" or "Export")
        {
            var export = id == "Export";
            var button = new Button
            {
                Command = command,
                Content = new WorkbenchIcon { Kind = id },
                Classes = { export ? "primary" : "tool" },
                Margin = export ? new Thickness(7, 0, 0, 0) : default
            };
            quickButtons[id] = button;
            QuickActions.Children.Add(button);
        }
        SetShortcuts(overrides);
    }

    internal void SetCommandLabel(string id, string label)
    {
        var item = items[id];
        item.Header = label;
        if (quickButtons.TryGetValue(id, out var button))
        {
            ToolTip.SetTip(button, $"{label}  {ShortcutMap.Display(item.InputGesture)}".Trim());
            Avalonia.Automation.AutomationProperties.SetName(button, label);
        }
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
                    button.Content = WorkbenchIcon.Caption("Export", "ExportLabel");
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
                System.Diagnostics.Trace.TraceWarning(UiLanguage.Format("SaveLayoutFailed", ex.Message));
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
            "NanoVideo", "Layouts");
        return new(directory, slot);
    }

    private void BuildPanelMenu()
    {
        var hide = MenuEntry("Hide", "Close");
        var detach = MenuEntry("Float", "Float");
        var restore = MenuEntry("Dock", "Dock");
        foreach (var tool in Workbench.Tools)
        {
            var panel = tool.Panel;
            var key = "Panel." + panel;
            var icon = panel switch
            {
                WorkbenchPanel.Assets => "Folder",
                WorkbenchPanel.Preview => "Screen",
                WorkbenchPanel.Source => "Video",
                WorkbenchPanel.Styles => "TextLayer",
                WorkbenchPanel.Console => "Code",
                WorkbenchPanel.Effects => "Effect",
                _ => panel.ToString()
            };
            var show = MenuEntry(key, icon, () => ShowPanel(panel));
            var close = MenuEntry(key, icon, () => Workbench.Hide(panel));
            var floatPanel = MenuEntry(key, icon, () => Workbench.Float(panel));
            var dock = MenuEntry(key, icon, () => Workbench.Dock(panel));
            PanelMenu.Items.Add(show);
            hide.Items.Add(close);
            detach.Items.Add(floatPanel);
            restore.Items.Add(dock);
            var panelIcon = show.Icon;
            var check = WorkbenchMenu.Icon("Check");
            PanelMenu.SubmenuOpened += (_, e) =>
            {
                if (!ReferenceEquals(e.Source, PanelMenu))
                {
                    return;
                }
                var visible = Workbench.IsVisible(panel);
                var floating = Workbench.IsFloating(panel);
                close.IsEnabled = visible;
                floatPanel.IsEnabled = !floating;
                dock.IsEnabled = floating;
                show.Icon = visible ? check : panelIcon;
            };
        }
        PanelMenu.Items.Add(new Separator());
        PanelMenu.Items.Add(hide);
        PanelMenu.Items.Add(detach);
        PanelMenu.Items.Add(restore);
    }

    private void BuildLayoutMenu()
    {
        LayoutMenu.Items.Add(MenuEntry("Studio", "Layout", () => Workbench.Apply(WorkbenchLayout.Studio)));
        LayoutMenu.Items.Add(MenuEntry("Programming", "Code", () => Workbench.Apply(WorkbenchLayout.Programming)));
        LayoutMenu.Items.Add(MenuEntry("Screening", "Screen", () => Workbench.Apply(WorkbenchLayout.Screening)));
        LayoutMenu.Items.Add(new Separator());
        LayoutMenu.Items.Add(MenuEntry("SaveLayout", "SaveAs", () =>
            OpenDialog(UiLanguage.Get("NameLayout"), null, name => store.SaveAs(name, Workbench.Capture()))));
        var personal = MenuEntry("PersonalLayouts", "Folder");
        LayoutMenu.Items.Add(personal);
        LayoutMenu.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.Source, LayoutMenu))
            {
                PopulatePresets(personal);
            }
        };
        LayoutMenu.Items.Add(new Separator());
        LayoutMenu.Items.Add(MenuEntry("ResetLayout", "Restore", () =>
        {
            Workbench.Apply(WorkbenchLayout.Studio);
            canSaveSession = true;
            LayoutStatus.IsVisible = false;
        }));
    }

    private void PopulatePresets(MenuItem personal)
    {
        personal.Items.Clear();
        try
        {
            foreach (var (name, layout) in store.Presets.OrderBy(pair => pair.Key, StringComparer.CurrentCulture))
            {
                var item = WorkbenchMenu.Item("Layout", name);
                item.Items.Add(MenuEntry("Apply", "Check", () => Workbench.Apply(layout)));
                item.Items.Add(MenuEntry("Change", "Save", () => OpenDialog(UiLanguage.Format("ConfirmUpdate", name), null,
                    _ => store.Update(name, Workbench.Capture()), true)));
                item.Items.Add(MenuEntry("Rename", "Edit", () =>
                    OpenDialog(UiLanguage.Get("RenameLayout"), name, value => store.Rename(name, value))));
                item.Items.Add(new Separator());
                item.Items.Add(MenuEntry("Delete", "Trash", () =>
                    OpenDialog(UiLanguage.Format("ConfirmDelete", name), null, _ => store.Delete(name), true)));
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
        LayoutStatus.Text = ex.Message;
        LayoutStatus.IsVisible = true;
        ToolTip.SetTip(LayoutStatus, ex.Message);
    }

    private static MenuItem MenuEntry(string key, string icon, Action? action = null)
    {
        var item = WorkbenchMenu.Item(icon, UiLanguage.Get(key), action);
        item.Tag = key;
        return item;
    }
}
