using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Dock.Avalonia.Controls;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WorkbenchLayoutTests
{
    [AvaloniaFact]
    public void ActiveToolHeaderRetainsCharcoalSurfaceAndUsesAccentForTheTitle()
    {
        var window = OpenWorkbench();
        try
        {
            var chrome = window.GetVisualDescendants().OfType<ToolChromeControl>().First(c => c.IsVisible);
            chrome.IsActive = true;
            Render(window);
            Assert.True(chrome.IsActive);
            var grip = chrome.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "PART_Grip");
            var title = grip.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_Title");
            Assert.Equal(Color.Parse("#242629"), Assert.IsAssignableFrom<ISolidColorBrush>(grip.Background).Color);
            Assert.Equal(Color.Parse("#73D8C1"), Assert.IsAssignableFrom<ISolidColorBrush>(title.Foreground).Color);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RoundedToolTabKeepsItsBoundsAndClickableCornersWhenSelected()
    {
        var window = OpenWorkbench();
        try
        {
            var tab = window.GetVisualDescendants().OfType<ToolTabStripItem>()
                .Single(item => item.DataContext is WorkbenchTool { Panel: WorkbenchPanel.Code });
            var bounds = tab.Bounds;
            var corner = tab.TranslatePoint(new Point(1, 1), window)!.Value;
            Assert.False(tab.IsSelected);
            window.MouseDown(corner, MouseButton.Left);
            window.MouseUp(corner, MouseButton.Left);
            Render(window);

            Assert.True(tab.IsSelected);
            Assert.Equal(bounds, tab.Bounds);
            var highlight = tab.GetVisualDescendants().OfType<Border>().First();
            Assert.Equal(new Thickness(1), highlight.BorderThickness);
            var outline = Assert.IsType<ISolidColorBrush>(highlight.BorderBrush, exactMatch: false);
            Assert.True(outline.Color.A > 0);
            Assert.True(highlight.CornerRadius.TopLeft > 0 && highlight.CornerRadius.TopLeft < highlight.Bounds.Height / 2);
            Assert.True(highlight.Bounds.Top > 0 && highlight.Bounds.Bottom < bounds.Height);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ToolDockClipsTheEntirePanelWhenTheWorkspaceResizes()
    {
        var window = OpenWorkbench();
        try
        {
            var docks = window.GetVisualDescendants().OfType<ToolDockControl>().ToArray();
            Assert.NotEmpty(docks);
            Assert.All(docks, AssertPanelClip);
            var width = docks[0].Bounds.Width;
            window.Width = window.MinWidth;
            Render(window);
            Assert.NotEqual(width, docks[0].Bounds.Width);
            Assert.All(docks, AssertPanelClip);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertPanelClip(ToolDockControl dock)
    {
        var clip = Assert.IsType<RectangleGeometry>(dock.Clip);
        Assert.Equal(new Rect(dock.Bounds.Size), clip.Rect);
        Assert.True(clip.RadiusX > 0);
        Assert.Equal(clip.RadiusX, clip.RadiusY);
        var strip = dock.GetVisualDescendants().OfType<ToolTabStrip>().Single();
        Assert.Equal(strip.ItemCount > 1, strip.Bounds.Height > 0);
    }

    [AvaloniaFact]
    public void LoadsDockedControlsAndChangesPresetsWithoutLosingEditableContent()
    {
        var window = OpenWorkbench();
        try
        {
            TextBox editor = new() { Text = "return frame.TimeSeconds;" };
            window.SetPanel(WorkbenchPanel.Code, editor);
            window.ShowPanel(WorkbenchPanel.Code);
            Render(window);
            Assert.Same(window, TopLevel.GetTopLevel(editor));
            Assert.Same(window.DataContext, editor.DataContext);
            Assert.True(editor.Bounds.Width > 0);
            Assert.True(editor.Bounds.Height > 0);
            window.Workbench.Apply(WorkbenchLayout.Programming);
            Render(window);
            Assert.Same(window, TopLevel.GetTopLevel(editor));
            Assert.Equal("return frame.TimeSeconds;", editor.Text);
            window.Workbench.Hide(WorkbenchPanel.Code);
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Code));
            var snapshot = window.Workbench.Capture();
            window.Workbench.Apply(WorkbenchLayout.Screening);
            Assert.True(window.Workbench.IsVisible(WorkbenchPanel.Code));
            window.Workbench.Apply(snapshot);
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Code));
            window.ShowPanel(WorkbenchPanel.Code);
            Render(window);
            Assert.Same(window, TopLevel.GetTopLevel(editor));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FloatRestoreAndDockKeepTheSameControl()
    {
        var window = OpenWorkbench();
        try
        {
            TextBlock sample = new() { Text = "节点属性" };
            window.SetPanel(WorkbenchPanel.Properties, sample);
            Render(window);
            Assert.Same(window, TopLevel.GetTopLevel(sample));
            window.Workbench.Float(WorkbenchPanel.Properties);
            Render(window);
            var host = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(sample));
            Assert.NotSame(window, host);
            Assert.True(host.IsVisible);
            Assert.True(window.Workbench.IsFloating(WorkbenchPanel.Properties));
            AssertPanelClip(sample.GetVisualAncestors().OfType<ToolDockControl>().Single());
            var snapshot = window.Workbench.Capture();
            Assert.Single(snapshot.Floating);
            window.Workbench.Apply(snapshot);
            Render(window);
            Assert.False(host.IsVisible);
            Assert.True(window.Workbench.IsFloating(WorkbenchPanel.Properties));
            window.Workbench.Dock(WorkbenchPanel.Properties);
            Render(window);
            Assert.False(window.Workbench.IsFloating(WorkbenchPanel.Properties));
            Assert.Same(window, TopLevel.GetTopLevel(sample));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void StudioMenusGroupCommandsAndFitAtMinimumWidthAcrossLanguages()
    {
        var folder = Directory.CreateTempSubdirectory("vm-menus-");
        var window = App.CreateMainWindow();
        var original = UiLanguage.Current;
        try
        {
            _ = new StudioController(window, new(folder.FullName));
            window.Width = window.MinWidth;
            window.Show();
            WindowHeaderAssertions.Check(window);
            var menus = window.MenuBar.Items.Cast<MenuItem>().ToArray();
            string[] groups = ["File", "Edit", "Assets", "Code", "Playback", "Visual", "View", "Layout", "Help"];
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Render(window);
                Assert.Equal(groups.Select(UiLanguage.Get), menus.Select(menu => menu.Header as string));
                var surface = window.Header.TitleBar;
                var menuEnd = window.MenuBar.TranslatePoint(new Point(window.MenuBar.Bounds.Width, 0), surface)!.Value;
                var actions = window.TaskCenter.TranslatePoint(default, surface)!.Value;
                Assert.True(menuEnd.X <= actions.X);
                Assert.Equal(UiLanguage.Get("Settings"), Assert.IsType<MenuItem>(menus[1].Items.Last()).Header);
                Assert.Equal(UiLanguage.Get("About"), Assert.IsType<MenuItem>(menus[^1].Items.Last()).Header);
            }

            Assert.False(window.QuickActions.IsVisible);
            Assert.Equal(4, window.QuickActions.Children.Count);
            Assert.Equal("Visual", window.Commands.Single(command => command.Id == "NewTimeline").Group);
            var refresh = window.Commands.Single(command => command.Id == "Refresh");
            Assert.Equal("Assets", refresh.Group);
            var item = menus[2].Items.OfType<MenuItem>().Single(entry => entry.Command == refresh.Command);
            var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            Assert.Equal(new KeyGesture(Key.R, modifier), item.InputGesture);
            Assert.Equal(2, menus[3].Items.OfType<Separator>().Count());
            foreach (var menu in menus)
            {
                Assert.IsType<MenuItem>(menu.Items.First());
                Assert.IsType<MenuItem>(menu.Items.Last());
                Assert.DoesNotContain(menu.Items.Zip(menu.Items.Skip(1)),
                    pair => pair.First is Separator && pair.Second is Separator);
                Assert.All(menu.Items.OfType<MenuItem>(), entry => Assert.NotNull(entry.Icon));
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public void TitleBarHostsMenuCommandsAndKeyboardBindings()
    {
        var window = OpenWorkbench();
        try
        {
            var executed = false;
            window.AddMenuCommand("文件", "测试", new RelayCommand(() => executed = true), new(Key.F8));
            Render(window);
            Assert.True(window.ExtendClientAreaToDecorationsHint);
            var first = Assert.IsType<MenuItem>(window.MenuBar.Items[0]);
            Assert.Equal("文件", first.Header);
            Assert.True(window.MenuBar.Bounds.Width > 0);
            Assert.Contains(window.MenuBar, window.Header.TitleBar.GetVisualDescendants());
            window.KeyPress(Key.F8, RawInputModifiers.None, PhysicalKey.F8, null);
            Assert.True(executed);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void ClampsDetachedPanelAfterRemovingASecondaryMonitor()
    {
        DetachedLayout detached = new(LayoutNode.Group(1, WorkbenchPanel.Preview), 4820, 1300, 1800, 900, 1.5);
        var result = detached.Fit([(new PixelRect(0, 0, 2560, 1440), 2)]);
        Assert.Equal(0, result.X);
        Assert.Equal(0, result.Y);
        Assert.Equal(1280, result.Width);
        Assert.Equal(720, result.Height);
    }

    [Fact]
    public void IndependentSessionsSharePresetUpdatesAndRejectDuplicates()
    {
        var directory = Directory.CreateTempSubdirectory("nanovideo-layout-");
        try
        {
            WorkbenchLayoutStore first = new(directory.FullName, 0);
            WorkbenchLayoutStore second = new(directory.FullName, 1);
            first.SaveSession(WorkbenchLayout.Studio);
            second.SaveSession(WorkbenchLayout.Programming);
            Assert.True(first.ReadSession().Main.Vertical);
            Assert.False(second.ReadSession().Main.Vertical);
            first.SaveAs("我的布局", WorkbenchLayout.Studio);
            Assert.Throws<InvalidDataException>(() => second.SaveAs("我的布局", WorkbenchLayout.Screening));
            second.Rename("我的布局", "预览工作台");
            first.Update("预览工作台", WorkbenchLayout.Screening);
            Assert.Equal(WorkbenchPanel.Preview, second.Presets["预览工作台"].Main.Children[0].Selected);
            second.Delete("预览工作台");
            Assert.Empty(first.Presets);
            WorkbenchLayout invalid = new(LayoutNode.Group(1, WorkbenchPanel.Code, WorkbenchPanel.Code), []);
            Assert.Throws<InvalidDataException>(() => first.SaveSession(invalid));
            Assert.True(first.ReadSession().IsValid());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static MainWindow OpenWorkbench()
    {
        MainWindow window = new() { DataContext = new ViewModels.MainWindowViewModel(Core.Projects.ProjectDocument.CreateDefault("测试")) };
        window.Show();
        Render(window);
        return window;
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var image = window.CaptureRenderedFrame();
        Assert.NotNull(image);
    }
}
