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
    private readonly Dictionary<string, MenuItem> commands = [];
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

        Workbench = new(this, layout);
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
        SizeChanged += (_, _) => QuickActions.IsVisible = Bounds.Width >= 980;
        UpdateChrome();
        Opened += (_, _) => UpdateChrome();
        ScalingChanged += (_, _) => UpdateChrome();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowDecorationMarginProperty || change.Property == WindowStateProperty)
            {
                UpdateChrome();
            }
        };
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
        if (!commands.TryGetValue(menu, out var group))
        {
            group = new() { Header = menu };
            MenuBar.Items.Insert(commands.Count, group);
            commands.Add(menu, group);
        }

        var icon = header switch
        {
            "欢迎页与最近工程" => "Clock",
            "新建工程…" => "New",
            "打开工程…" or "在新窗口打开…" => "FolderOpen",
            "保存" => "Save",
            "另存为…" => "SaveAs",
            "导入素材…" => "Import",
            "收集项目素材" => "Collect",
            "从备份恢复…" => "Restore",
            "偏好设置…" => "Settings",
            "撤销" => "Undo",
            "重做" => "Redo",
            "导出视频…" => "Export",
            "编辑所选节点" => "Code",
            "允许本次运行…" or "播放 / 暂停" => "Play",
            "停止并撤销授权" => "Stop",
            "回到起点" => "ToStart",
            "场景与镜头…" => "Scenes",
            _ => null
        };
        group.Items.Add(new MenuItem
        {
            Header = header, Command = command, InputGesture = gesture,
            Icon = icon is null ? null : WorkbenchIcon.Create(icon)
        });
        if (icon is "Save" or "Undo" or "Redo" or "Export")
        {
            var export = icon == "Export";
            var button = new Button
            {
                Command = command,
                Content = export ? WorkbenchIcon.Caption(icon, "导出") : new WorkbenchIcon { Kind = icon },
                Classes = { export ? "primary" : "tool" },
                Margin = export ? new Thickness(7, 0, 0, 0) : default
            };
            ToolTip.SetTip(button, $"{header.TrimEnd('…')}  {gesture}");
            Avalonia.Automation.AutomationProperties.SetName(button, header);
            QuickActions.Children.Add(button);
        }
        if (gesture is not null)
        {
            KeyBindings.Add(new KeyBinding { Gesture = gesture, Command = command });
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (canSaveSession)
        {
            try
            {
                store.SaveSession(Workbench.Capture());
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("无法保存窗口布局 {0}", ex.Message);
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

    private void UpdateChrome()
    {
        var fullScreen = WindowState == WindowState.FullScreen;
        var left = !fullScreen && OperatingSystem.IsMacOS() ? Math.Max(92, WindowDecorationMargin.Left) : 12;
        var right = !fullScreen && OperatingSystem.IsWindows() ? Math.Max(148, WindowDecorationMargin.Right) : 12;
        TitleBar.Margin = new Thickness(left, 0, right, 0);
    }

    private void BuildPanelMenu()
    {
        foreach (var tool in Workbench.Tools)
        {
            var panel = tool.Panel;
            MenuItem show = new() { Header = tool.Title, Command = new RelayCommand(() => ShowPanel(panel)) };
            PanelMenu.Items.Add(show);
        }

        PanelMenu.Items.Add(new Separator());
        MenuItem hide = new() { Header = "隐藏面板" };
        MenuItem detach = new() { Header = "浮动面板" };
        MenuItem restore = new() { Header = "停靠到主窗口" };
        foreach (var tool in Workbench.Tools)
        {
            var panel = tool.Panel;
            AddAction(hide, tool.Title, () => Workbench.Hide(panel));
            AddAction(detach, tool.Title, () => Workbench.Float(panel));
            AddAction(restore, tool.Title, () => Workbench.Dock(panel));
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
        AddAction(LayoutMenu, "另存布局…", () => OpenDialog("另存布局", null, name => store.SaveAs(name, Workbench.Capture())));
        MenuItem personal = new() { Header = "个人布局" };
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
                AddAction(item, "更新…", () => OpenDialog($"用当前布局更新「{name}」？", null,
                    _ => store.Update(name, Workbench.Capture()), true));
                AddAction(item, "重命名…", () => OpenDialog("重命名布局", name, value => store.Rename(name, value)));
                AddAction(item, "删除…", () => OpenDialog($"删除布局「{name}」？", null, _ => store.Delete(name), true));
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

    private static void AddAction(MenuItem menu, string header, Action action)
    {
        menu.Items.Add(new MenuItem { Header = header, Command = new RelayCommand(action) });
    }
}
