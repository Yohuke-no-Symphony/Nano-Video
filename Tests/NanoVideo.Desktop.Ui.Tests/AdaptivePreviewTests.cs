using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AdaptivePreviewTests
{
    [AvaloniaFact]
    public void SimplificationIsExplicitAndDoesNotOverrideResolutionOrPause()
    {
        var model = new PlaybackViewModel { Quality = PreviewQuality.Half };
        var panel = new PreviewPanel(model, new());
        var window = new Window { Content = panel, Width = 680, Height = 360 };
        try
        {
            window.Show();
            var toggle = panel.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                .Single(t => t.Name == "SimplifiedPreview");
            var badge = panel.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PreviewFidelity");
            Assert.False(model.ShouldSimplify(true));
            Assert.False(toggle.IsChecked);
            Assert.False(badge.IsVisible);
            var position = toggle.TranslatePoint(new Rect(toggle.Bounds.Size).Center, window)!.Value;
            window.MouseMove(position);
            window.MouseDown(position, MouseButton.Left);
            window.MouseUp(position, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(model.SimplifiedPreview);
            Assert.True(model.ShouldSimplify(true));
            Assert.False(model.ShouldSimplify(false));
            model.Playing = true;
            Assert.True(model.ShouldSimplify(false));
            model.ShowingSimplified = true;
            Assert.True(badge.IsVisible);
            model.Playing = false;
            Assert.False(model.ShouldSimplify(false));
            Assert.True(toggle.IsChecked);
            model.ShowingSimplified = false;
            Assert.False(badge.IsVisible);
            Assert.Equal(PreviewQuality.Half, model.Quality);
            model.SimplifiedPreview = false;
            Assert.False(toggle.IsChecked);
            Assert.False(model.ShouldSimplify(true));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void PlaybackAndPauseCannotOvershootTheFinalSourceFrame()
    {
        var cadence = PreviewCadence.Create(new(60), 0, 0, 1);
        Assert.Equal(59, cadence.Horizon(.999));
        Assert.Equal(59, cadence.SlotAt(1));
        Assert.Equal(60, (cadence with { Duration = 1.001 }).SlotAt(1.001));
        Assert.Equal(0, (cadence with { Duration = 0 }).SlotAt(0));
        var trimmed = cadence with { Start = .7, Duration = 1 - .7 };
        Assert.Equal(17, trimmed.SlotAt(1 - .7));
        Assert.Equal(17, trimmed.Horizon(.29));
        Assert.Equal(15, PreviewCadence.Create(new(30000, 1001), 0, 0, 1).SlotAt(15 * 1001d / 30000));
    }

    [Fact]
    public void OnlyAutomaticPreviewAdaptsAndRestoresFullResolutionWhenPaused()
    {
        var quality = new AdaptivePreview();
        int Select(PreviewQuality level = PreviewQuality.Auto) => quality.Select(level, true, false, true);
        Assert.Equal(1, Select());
        Assert.Equal(2, quality.Select(PreviewQuality.Auto, false, true, true));
        quality.Observe(1, .02, 1d / 60);
        Assert.Equal(1, Select());
        for (var i = 0; i < 6; i++)
        {
            quality.Observe(Select(), .02, 1d / 60);
        }
        Assert.Equal(4, Select());
        Assert.Equal(1, Select(PreviewQuality.Full));
        Assert.Equal(2, Select(PreviewQuality.Half));
        Assert.Equal(1, quality.Select(PreviewQuality.Quarter, true, false, false));
        Assert.Equal(4, quality.Select(PreviewQuality.Quarter, false, false));
        Assert.Equal(1, quality.Select(PreviewQuality.Auto, false, false));
        for (var i = 0; i < 60; i++)
        {
            quality.Observe(Select(), .002, 1d / 60);
        }
        Assert.Equal(1, Select());
        Assert.Equal(4, Select(PreviewQuality.Quarter));
        Assert.Equal(1, quality.Select(PreviewQuality.Full, true, true, true));
    }

    [AvaloniaFact]
    public void QualityMenuReportsCurrentScaleAndRetainsTheManualChoiceOnPause()
    {
        var original = UiLanguage.Current;
        var model = new PlaybackViewModel { CanPlay = true };
        var changes = 0;
        model.QualityChanged += () => changes++;
        var panel = new PreviewPanel(model, new());
        var window = new Window { Content = panel, Width = 440, Height = 300 };
        try
        {
            window.Show();
            UiLanguage.Use("en-US");
            using var bitmap = window.CaptureRenderedFrame();
            var button = panel.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "PreviewQuality");
            Assert.Equal("Preview quality", AutomationProperties.GetName(button));
            Assert.Equal(PreviewQuality.Full, model.Quality);
            Assert.Contains("Full", button.Content!.ToString());
            var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var menu = Assert.IsType<MenuFlyout>(button.Flyout);
            Assert.True(menu.IsOpen);
            Assert.Equal(4, menu.Items.Count);
            Assert.Equal([PreviewQuality.Full, PreviewQuality.Half, PreviewQuality.Quarter, PreviewQuality.Auto],
                menu.Items.OfType<MenuItem>().Select(item => (PreviewQuality)item.Tag!));
            var quarter = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, PreviewQuality.Quarter));
            Assert.Contains("480 × 270", quarter.Header!.ToString());
            var popup = TopLevel.GetTopLevel(quarter);
            Assert.NotNull(popup);
            popup.UpdateLayout();
            Assert.True(quarter.IsEffectivelyVisible);
            Assert.True(quarter.Bounds is { Width: > 30, Height: > 10 }, quarter.Bounds.ToString());
            var center = quarter.TranslatePoint(new Rect(quarter.Bounds.Size).Center, popup)!.Value;
            popup.MouseMove(center);
            popup.MouseDown(center, MouseButton.Left);
            popup.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.False(menu.IsOpen);
            Assert.Equal(PreviewQuality.Quarter, model.Quality);
            Assert.Equal(1, changes);
            model.PreviewDivisor = 4;
            model.PreviewDivisor = 1;
            UiLanguage.Use("zh-CN");
            Assert.Contains("1/4", button.Content!.ToString());
            Assert.DoesNotContain("全清", button.Content!.ToString());
            Assert.Contains("全清", ToolTip.GetTip(button)!.ToString());
            menu.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var auto = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, PreviewQuality.Auto));
            Assert.NotNull(TopLevel.GetTopLevel(auto));
            Assert.True(auto.Focus(NavigationMethod.Directional));
            Assert.True(auto.IsFocused);
            auto.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Dispatcher.UIThread.RunJobs();
            Assert.False(menu.IsOpen);
            Assert.Equal(PreviewQuality.Auto, model.Quality);
            model.PreviewDivisor = 2;
            Assert.Contains("自动 · 1/2", button.Content!.ToString());
            UiLanguage.Use("ja-JP");
            Assert.Equal(UiLanguage.Get("PreviewQuality"), AutomationProperties.GetName(button));
            foreach (var width in new[] { 230, 310, 385, 475, 555, 720 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var fit = panel.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "PreviewFit");
                var x = fit.TranslatePoint(default, panel)!.Value.X;
                Assert.InRange(x, 0, panel.Bounds.Width - fit.Bounds.Width);
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void FailedQualityWriteKeepsTheCurrentChoiceUntilAnExplicitRetry()
    {
        var root = Directory.CreateTempSubdirectory("nv-quality-failed-write-");
        var host = new StudioHost(root.FullName);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        try
        {
            window.Show();
            var model = Transport(window);
            var project = studio.Document;
            var revision = studio.Revision;
            var notifications = 0;
            host.SettingsChanged += () => notifications++;
            var blocked = root.CreateSubdirectory("settings.json");
            model.SelectQuality(PreviewQuality.Quarter);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(PreviewQuality.Full, model.Quality);
            Assert.Equal(PreviewQuality.Full, studio.SourceMonitor.Quality);
            Assert.Equal("Full", host.Settings.PreviewQuality);
            Assert.Equal(0, notifications);
            Assert.Single(window.OwnedWindows).Close();
            blocked.Delete();
            model.SelectQuality(PreviewQuality.Quarter);
            Assert.Equal(1, notifications);
            Assert.Equal(PreviewQuality.Quarter, studio.SourceMonitor.Quality);
            Assert.Equal("Quarter", new StudioHost(root.FullName).Settings.PreviewQuality);
            Assert.Same(project, studio.Document);
            Assert.Equal(revision, studio.Revision);
            Assert.Null(studio.Edits.Peek(project.TimelineId, true));
            Assert.Null(studio.Edits.Peek(null, true));
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void SelectionIsSharedByOpenWindowsAndRestoredWithoutPersistingTransientFrameSizes()
    {
        var root = Directory.CreateTempSubdirectory("nv-quality-");
        var path = Path.Combine(root.FullName, "settings.json");
        File.WriteAllText(path, """{"PreviewQuality":"unknown","BackupCount":7}""");
        var host = new StudioHost(root.FullName);
        var first = App.CreateMainWindow();
        var second = App.CreateMainWindow();
        var a = new StudioController(first, host);
        var b = new StudioController(second, host);
        try
        {
            first.Show();
            second.Show();
            var one = Transport(first);
            var two = Transport(second);
            Assert.Equal(PreviewQuality.Full, one.Quality);
            Assert.Equal(PreviewQuality.Full, b.SourceMonitor.Quality);
            Assert.Equal(7, host.Settings.BackupCount);
            var original = a.Document;
            one.SelectQuality(PreviewQuality.Half);
            Assert.Equal(PreviewQuality.Half, two.Quality);
            var preferences = new PreferencesViewModel(host.Settings, first.Commands);
            two.SelectQuality(PreviewQuality.Quarter);
            host.Configure(preferences.Build(host.Settings));
            Assert.Equal(PreviewQuality.Quarter, one.Quality);
            Assert.Equal(PreviewQuality.Quarter, a.SourceMonitor.Quality);
            two.PreviewDivisor = 1;
            Assert.Equal("Quarter", new StudioHost(root.FullName).Settings.PreviewQuality);
            one.SelectQuality(PreviewQuality.Auto);
            one.PreviewDivisor = 4;
            Assert.Equal("Auto", JsonFile.Read<UserSettings>(path).PreviewQuality);
            two.SelectQuality(PreviewQuality.Full);
            Assert.Equal("Full", new StudioHost(root.FullName).Settings.PreviewQuality);
            Assert.Same(original, a.Document);
        }
        finally
        {
            second.Close();
            first.Close();
            root.Delete(true);
        }
    }

    private static PlaybackViewModel Transport(MainWindow window) =>
        Assert.IsType<PlaybackViewModel>(Assert.IsType<PreviewPanel>(
            window.Workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Preview).Body.Content).DataContext);
}
