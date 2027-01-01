using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PreviewFrameRateMenuTests
{
    [Fact]
    public void OnlySupportedCapsArePersistableAndSteppingUsesTheTimelineRate()
    {
        Assert.Equal(0, new UserSettings().PreviewFrameRate);
        Assert.Equal([0, 15, 24, 25, 30, 50, 60], PreviewFrameRates.Choices);
        Assert.All(PreviewFrameRates.Choices, value => Assert.Equal(value, PreviewFrameRates.Normalize(value)));
        Assert.Equal(0, PreviewFrameRates.Normalize(-1));
        Assert.Equal(0, PreviewFrameRates.Normalize(48));

        var model = new PlaybackViewModel();
        var timeline = new ProjectDocument("Preview", 1920, 1080, new(60000, 1001));
        model.Configure(timeline, 10);
        var requested = 0;
        var changes = 0;
        model.PreviewFrameRateRequested += value => requested = value;
        model.PreviewFrameRateChanged += () => changes++;
        model.SelectPreviewFrameRate(30);
        Assert.Equal(30, requested);
        Assert.Equal(0, model.PreviewFrameRate);
        Assert.Equal(0, changes);
        model.PreviewFrameRate = requested;
        requested = 0;
        model.SelectPreviewFrameRate(30);
        Assert.Equal(0, requested);
        Assert.Equal(1, changes);
        Assert.Equal(timeline.FrameRate, model.Rate);
        var target = 0d;
        model.SeekRequested += value => target = value;
        model.Step(1);
        Assert.Equal(1001d / 60000, target, 12);

        model.Configure(timeline with { FrameRate = new(60) }, 10);
        model.SetPosition(59.25 / 60);
        model.Playing = true;
        model.PauseAtFrameRequested += value =>
        {
            model.Playing = false;
            model.SetPosition(value);
        };
        model.Step(1);
        Assert.False(model.Playing);
        Assert.Equal(59d / 60, model.Position, 12);
    }

    [AvaloniaFact]
    public void MouseAndKeyboardChangeOnlyThePreviewAndRetainTheCapAcrossTimelineRates()
    {
        var original = UiLanguage.Current;
        var model = new PlaybackViewModel { Quality = PreviewQuality.Half, PreviewDivisor = 2 };
        var document = ProjectDocument.CreateDefault("Preview");
        model.Configure(document, 10);
        var panel = new PreviewPanel(model, new());
        var window = new Window { Content = panel, Width = 720, Height = 340 };
        try
        {
            window.Show();
            UiLanguage.Use("en-US");
            using var frame = window.CaptureRenderedFrame();
            Button Find(string name) => panel.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);
            var button = Find("PreviewFrameRate");
            var menu = Assert.IsType<MenuFlyout>(button.Flyout);
            var items = menu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal("Preview frame rate", AutomationProperties.GetName(button));
            Assert.Equal(PreviewFrameRates.Choices, items.Select(item => (int)item.Tag!));
            Assert.Contains("60 fps", Assert.IsType<string>(button.Content));
            Assert.Contains("Match timeline", Assert.IsType<string>(items[0].Header));
            Assert.Equal(0, Checked());
            Click(button);
            Assert.True(menu.IsOpen);
            var choice = items.Single(item => Equals(item.Tag, 30));
            Click(choice);
            Assert.False(menu.IsOpen);
            Assert.Equal(30, model.PreviewFrameRate);
            Assert.Equal(30, Checked());
            Assert.Contains("30 / 60 fps", Assert.IsType<string>(button.Content));
            Assert.Contains("Timeline 60 fps", Assert.IsType<string>(ToolTip.GetTip(button)));
            model.Playing = true;
            model.Configure(document with { FrameRate = new(24000, 1001) }, 10);
            Assert.Equal(30, model.PreviewFrameRate);
            var actual = (24000d / 1001).ToString("0.###");
            Assert.Contains(actual, Assert.IsType<string>(button.Content));
            Assert.Contains(actual, Assert.IsType<string>(choice.Header));
            Assert.Equal(30, Checked());
            model.Playing = false;
            Assert.Equal(PreviewQuality.Half, model.Quality);
            Assert.Equal(2, model.PreviewDivisor);

            foreach (var language in new[] { "zh-CN", "en-US", "ja-JP" })
            {
                UiLanguage.Use(language);
                Assert.Equal(UiLanguage.Get("PreviewFrameRate"), AutomationProperties.GetName(button));
                Assert.Equal(UiLanguage.Format("PreviewFrameRateFollow", actual), items[0].Header);
                foreach (var width in new[] { 720, 555, 475, 385, 310, 230 })
                {
                    window.Width = width;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    foreach (var control in new[] { Find("PreviewPlay"), button, Find("PreviewQuality"), Find("PreviewFit") })
                    {
                        var x = control.TranslatePoint(default, panel)!.Value.X;
                        Assert.True(control.IsEffectivelyVisible && control.Bounds.Width > 0);
                        Assert.InRange(x, 0, panel.Bounds.Width - control.Bounds.Width);
                    }
                }
            }
            Click(button);
            Assert.True(menu.IsOpen);
            Assert.True(items[0].Focus(NavigationMethod.Directional));
            items[0].RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Dispatcher.UIThread.RunJobs();
            Assert.False(menu.IsOpen);
            Assert.Equal(0, Checked());
            Assert.Equal(0, model.PreviewFrameRate);
            Assert.Equal(PreviewQuality.Half, model.Quality);

            int Checked() => (int)items.Single(item => ((WorkbenchIcon)item.Icon!).Opacity == 1).Tag!;
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void RateIsGlobalAndIndependentOfManualQualityAndProjectHistory()
    {
        var root = Directory.CreateTempSubdirectory("nv-preview-rate-");
        var path = Path.Combine(root.FullName, "settings.json");
        File.WriteAllText(path, """{"PreviewFrameRate":99,"PreviewQuality":"Half","BackupCount":7}""");
        var host = new StudioHost(root.FullName);
        var first = App.CreateMainWindow();
        var second = App.CreateMainWindow();
        var studio = new StudioController(first, host);
        _ = new StudioController(second, host);
        try
        {
            first.Show();
            second.Show();
            first.ShowPanel(WorkbenchPanel.Preview);
            second.ShowPanel(WorkbenchPanel.Preview);
            Dispatcher.UIThread.RunJobs();
            first.UpdateLayout();
            second.UpdateLayout();
            var one = Transport(first);
            var two = Transport(second);
            var limit = Math.Min(512, PreviewGpuCache.MaximumMiB);
            var original = studio.Document;
            var revision = studio.Revision;
            Assert.Equal(0, host.Settings.PreviewFrameRate);
            Assert.Equal(PreviewQuality.Half, two.Quality);
            var preferences = new PreferencesViewModel(host.Settings, first.Commands);
            preferences.Rendering.CacheMode = 1;
            preferences.Rendering.CacheMiB = limit;
            one.SelectPreviewFrameRate(30);
            Assert.Equal(30, two.PreviewFrameRate);
            host.Configure(preferences.Build(host.Settings));
            Assert.Equal(limit, Preview(first).GpuCacheMiB);
            Assert.Equal(limit, Preview(second).GpuCacheMiB);
            Assert.Equal(30, one.PreviewFrameRate);
            Assert.Equal(PreviewQuality.Half, one.Quality);
            two.SelectQuality(PreviewQuality.Quarter);
            Assert.Equal(30, one.PreviewFrameRate);
            two.SelectPreviewFrameRate(24);
            Assert.Equal(24, one.PreviewFrameRate);
            Assert.Equal(PreviewQuality.Quarter, studio.SourceMonitor.Quality);
            var reopened = new StudioHost(root.FullName);
            Assert.Equal(limit, reopened.Settings.PreviewGpuCacheMiB);
            Assert.Equal(24, reopened.Settings.PreviewFrameRate);
            Assert.Equal("Quarter", reopened.Settings.PreviewQuality);
            Assert.Equal(7, reopened.Settings.BackupCount);
            one.SelectPreviewFrameRate(0);
            Assert.Equal(0, two.PreviewFrameRate);
            Assert.Equal(0, JsonFile.Read<UserSettings>(path).PreviewFrameRate);
            host.Configure(host.Settings with { PreviewGpuCacheMiB = 0 });
            Assert.Equal(0, Preview(first).GpuCacheMiB);
            Assert.Equal(0, Preview(second).GpuCacheMiB);
            Assert.Equal(PreviewQuality.Quarter, two.Quality);
            Assert.Same(original, studio.Document);
            Assert.Equal(revision, studio.Revision);
            Assert.Null(studio.Edits.Peek(original.TimelineId, true));
            Assert.Null(studio.Edits.Peek(null, true));
        }
        finally
        {
            second.Close();
            first.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void FailedPreferenceWriteKeepsThePreviousRateAndAllowsRetry()
    {
        var root = Directory.CreateTempSubdirectory("nv-preview-rate-retry-");
        var host = new StudioHost(root.FullName);
        var window = App.CreateMainWindow();
        _ = new StudioController(window, host);
        try
        {
            window.Show();
            var model = Transport(window);
            var changes = 0;
            model.PreviewFrameRateChanged += () => changes++;
            var blocked = root.CreateSubdirectory("settings.json");
            model.SelectPreviewFrameRate(30);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, model.PreviewFrameRate);
            Assert.Equal(0, host.Settings.PreviewFrameRate);
            Assert.Equal(0, changes);
            Assert.Single(window.OwnedWindows).Close();
            blocked.Delete();
            model.SelectPreviewFrameRate(30);
            Assert.Equal(1, changes);
            Assert.Equal(30, model.PreviewFrameRate);
            Assert.Equal(30, new StudioHost(root.FullName).Settings.PreviewFrameRate);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    private static void Click(Control control)
    {
        var window = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(control));
        window.UpdateLayout();
        var point = control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static SkiaFrameView Preview(MainWindow window) =>
        Assert.IsType<PreviewPanel>(window.Workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Preview)
            .Body.Content).GetVisualDescendants().OfType<SkiaFrameView>().Single();

    private static PlaybackViewModel Transport(MainWindow window) =>
        Assert.IsType<PlaybackViewModel>(Assert.IsType<PreviewPanel>(
            window.Workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Preview).Body.Content).DataContext);
}
