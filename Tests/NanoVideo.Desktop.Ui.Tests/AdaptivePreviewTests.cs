using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AdaptivePreviewTests
{
    [AvaloniaFact]
    public void PlaybackAndPauseCannotOvershootTheFinalSourceFrame()
    {
        var ticker = new PlaybackTicker();
        Assert.Equal(59, ticker.FrameAt(.999, 1, new(60), true));
        Assert.Equal(59, ticker.FrameAt(1, 1, new(60), false));
        Assert.Equal(60, ticker.FrameAt(1.001, 1.001, new(60), false));
        Assert.Equal(0, ticker.FrameAt(0, 0, new(60), false));
        Assert.Equal(15, ticker.FrameAt(15 * 1001d / 30000, 1, new(30000, 1001), false));
    }

    [Fact]
    public void SustainedWorkScalesOnlyAutomaticPreviewAndPausingAlwaysRestoresTheOriginal()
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
        Assert.Equal(1, quality.Select(PreviewQuality.Quarter, false, false, true));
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
            Assert.Contains("Auto", button.Content!.ToString());
            model.PreviewDivisor = 2;
            Assert.Contains("1/2", button.Content!.ToString());
            var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var menu = Assert.IsType<MenuFlyout>(button.Flyout);
            Assert.True(menu.IsOpen);
            Assert.Equal(4, menu.Items.Count);
            var quarter = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, PreviewQuality.Quarter));
            quarter.Command!.Execute(null);
            menu.Hide();
            Assert.Equal(PreviewQuality.Quarter, model.Quality);
            Assert.Equal(1, changes);
            model.PreviewDivisor = 1;
            UiLanguage.Use("zh-CN");
            Assert.Contains("1/4", button.Content!.ToString());
            Assert.Contains("全清", button.Content!.ToString());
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
}
