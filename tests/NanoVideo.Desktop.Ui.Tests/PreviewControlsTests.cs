using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PreviewControlsTests
{
    [AvaloniaFact]
    public void PreviewActionsFollowTheActiveDockAndRemainClickableInNarrowWindows()
    {
        var original = UiLanguage.Current;
        var window = App.CreateMainWindow();
        var model = new PlaybackViewModel { Quality = PreviewQuality.Auto, PreviewDivisor = 4, PreviewFrameRate = 30 };
        model.Configure(new ProjectDocument("Preview", 3840, 2160, new(60000, 1001)), 60);
        var panel = new PreviewPanel(model, new());
        var header = panel.Header;
        var workbench = window.Workbench;
        window.SetPanel(WorkbenchPanel.Preview, panel);
        try
        {
            window.Show();
            window.ShowPanel(WorkbenchPanel.Preview);
            Render(window);
            Assert.Same(model, header.DataContext);
            Assert.Equal("3840 × 2160", header.CanvasDimensions.Text);
            Assert.True(header.CanvasDimensions.IsEffectivelyVisible);
            CheckHeader(window);
            var body = workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body;
            body.IsEnabled = false;
            Assert.False(header.QualityButton.IsEffectivelyEnabled);
            body.IsEnabled = true;
            Click(header.PreviewFrameRate);
            var menu = Assert.IsType<MenuFlyout>(header.PreviewFrameRate.Flyout);
            Assert.True(menu.IsOpen);
            menu.Hide();
            Click(header.SimplifiedPreview);
            Assert.True(model.SimplifiedPreview);
            Click(header.PreviewTransparencyGrid);
            Assert.True(model.TransparencyGrid);
            window.ShowPanel(WorkbenchPanel.Graph);
            Render(window);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<PreviewHeader>(), h => h.IsEffectivelyVisible);
            window.ShowPanel(WorkbenchPanel.Preview);
            Render(window);
            CheckHeader(window);
            workbench.Float(WorkbenchPanel.Preview);
            Render(window);
            var floating = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(panel));
            Assert.NotSame(window, floating);
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                foreach (var width in new[] { 700, 520, 475, 400, 350, 310, 270, 240 })
                {
                    floating.Width = width;
                    Render(floating);
                    CheckHeader(floating);
                    foreach (var control in new Control[] { panel.PreviewMute, panel.PreviewVolume, panel.PreviewFit })
                    {
                        CheckBounds(control, panel);
                    }
                }
            }
            Click(header.QualityButton);
            var quality = Assert.IsType<MenuFlyout>(header.QualityButton.Flyout);
            Assert.True(quality.IsOpen);
            quality.Hide();
            workbench.Dock(WorkbenchPanel.Preview);
            Render(window);
            CheckHeader(window);
            Assert.True(header.PreviewTransparencyGrid.IsChecked);
            Assert.True(header.SimplifiedPreview.IsChecked);
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }

        void CheckHeader(Window host)
        {
            Assert.Same(header, Assert.Single(host.GetVisualDescendants().OfType<PreviewHeader>()));
            var grip = Assert.Single(header.GetVisualAncestors().OfType<Grid>(), grid => grid.Name == "PART_Grip");
            var chrome = Assert.IsType<ToolChromeControl>(grip.FindAncestorOfType<ToolChromeControl>());
            Assert.Same(panel.FindAncestorOfType<ToolDockControl>(), chrome.FindAncestorOfType<ToolDockControl>());
            foreach (var button in grip.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
            {
                CheckBounds(button, grip);
            }
            Assert.True(header.PreviewFrameRate.IsEffectivelyVisible);
            Assert.True(header.QualityButton.IsEffectivelyVisible);
        }
    }

    [AvaloniaFact]
    public void MutingPreservesTheSliderAndOnlyTheLevelIsRememberedForNewWindows()
    {
        var root = Directory.CreateTempSubdirectory("nv-preview-sound-");
        var original = UiLanguage.Current;
        try
        {
            var host = new StudioHost(root.FullName);
            var window = App.CreateMainWindow();
            var studio = new StudioController(window, host);
            var document = studio.Document;
            var revision = studio.Revision;
            try
            {
                window.Show();
                window.ShowPanel(WorkbenchPanel.Preview);
                Render(window);
                var panel = Assert.Single(window.GetVisualDescendants().OfType<PreviewPanel>());
                var audio = Assert.IsType<PlaybackViewModel>(panel.DataContext).Audio;
                var output = new List<double>();
                audio.OutputChanged += output.Add;
                Assert.Equal(1, audio.OutputVolume);
                Click(panel.PreviewVolume);
                Assert.InRange(audio.Volume, 0.45, 0.55);
                Render(window);
                var thumb = Assert.Single(panel.PreviewVolume.GetVisualDescendants().OfType<Thumb>());
                var start = thumb.TranslatePoint(new Rect(thumb.Bounds.Size).Center, window)!.Value;
                var end = start.WithX(start.X + 18);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                Assert.InRange(audio.Volume, 0.65, 0.85);
                Assert.Equal(audio.Volume, output.Last());
                window.MouseUp(end, MouseButton.Left);
                var before = audio.Volume;
                Click(panel.PreviewMute);
                Assert.True(audio.IsMuted);
                Assert.Equal(0, output.Last());
                Assert.Equal(before, panel.PreviewVolume.Value);
                foreach (var pack in UiLanguage.Packs)
                {
                    UiLanguage.Use(pack.LanguageID);
                    Render(window);
                    Assert.Equal(UiLanguage.Get("PreviewUnmute"), AutomationProperties.GetName(panel.PreviewMute));
                    Assert.Equal(UiLanguage.Get("PreviewVolume"), AutomationProperties.GetName(panel.PreviewVolume));
                }
                Click(panel.PreviewMute);
                Assert.Equal(before, output.Last());
                Assert.False(audio.IsMuted);
                panel.PreviewVolume.Value = 0;
                Assert.True(audio.IsSilent);
                Click(panel.PreviewMute);
                panel.PreviewVolume.Value = 0.36;
                Assert.Equal(0, output.Last());
                Assert.True(audio.IsSilent);
                Assert.Same(document, studio.Document);
                Assert.Equal(revision, studio.Revision);
                Assert.Equal(0.36, host.WindowState.PreviewVolume, 6);
            }
            finally
            {
                window.Close();
            }
            var next = new StudioHost(root.FullName).Create();
            try
            {
                var tool = next.Workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Preview);
                var audio = Assert.IsType<PlaybackViewModel>(Assert.IsType<PreviewPanel>(tool.Body.Content).DataContext).Audio;
                Assert.Equal(0.36, audio.OutputVolume, 6);
                Assert.False(audio.IsMuted);
            }
            finally
            {
                next.Close();
            }
        }
        finally
        {
            UiLanguage.Use(original);
            root.Delete(true);
        }
    }

    private static void CheckBounds(Control control, Control parent)
    {
        var point = control.TranslatePoint(default, parent)!.Value;
        Assert.True(control.IsEffectivelyVisible && control.Bounds.Width > 0 && point.X >= -1 &&
                    point.X + control.Bounds.Width <= parent.Bounds.Width + 1,
            $"{control.Name} at {point.X} width {control.Bounds.Width} in {parent.Name} width {parent.Bounds.Width}");
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
    }

    private static void Click(Control control)
    {
        var host = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(control));
        var point = control.TranslatePoint(new Rect(control.Bounds.Size).Center, host)!.Value;
        host.MouseMove(point);
        host.MouseDown(point, MouseButton.Left);
        host.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
