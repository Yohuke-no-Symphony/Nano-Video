using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.Rendering;
using VisualMusic.Desktop.Studio;
using VisualMusic.Desktop.Timeline;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class TimelinePanelTests
{
    [AvaloniaFact]
    public void ScrubbingSceneSelectionAndTrackOffsetsUseTheSameZoomedWindow()
    {
        var model = new PlaybackViewModel();
        model.Configure(ProjectDocument.CreateDefault("时间线"), 100);
        model.SeekRequested += model.SetPosition;
        var started = 0;
        var ended = 0;
        model.ScrubStarted += () => started++;
        model.ScrubFinished += () => ended++;
        var panel = new TimelinePanel(model);
        panel.SetTracks(2, [new(Guid.NewGuid(), "开头", 0), new(Guid.NewGuid(), "第二节", 42)]);
        var master = new AudioTimeline(model, [0, .5f, .8f, .1f]);
        var strip = new TrackStrip(model, 100, .5, [.1f, .2f], null);
        panel.AddTrack(new TextBlock { Text = "主音轨" }, master, 46);
        panel.AddTrack(new TextBlock { Text = "副轨" }, strip, 46);
        var window = new Window { Width = 740, Height = 200, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            if (Environment.GetEnvironmentVariable("VISUAL_MUSIC_TIMELINE_CAPTURE") is { } folderPath)
            {
                frame?.Save(Path.Combine(folderPath, "timeline-tracks.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var scene = panel.GetVisualDescendants().OfType<SceneStrip>().Single();
            var cursor = panel.GetVisualDescendants().OfType<TimelineCursor>().Single();
            Assert.Equal(At(window, ruler, 0).X, At(window, master, 0).X);
            Assert.Equal(At(window, cursor, 1).X, At(window, strip, 1).X);
            Assert.True(cursor.Bounds.Height >= ruler.Bounds.Height + scene.Bounds.Height + 92);
            Click(window, At(window, scene, .75));
            Assert.Equal(42, model.Position);
            Drag(window, At(window, master, .25), At(window, master, .5));
            Assert.Equal(50, model.Position, 5);
            Assert.Equal(1, started);
            Assert.Equal(1, ended);
            Click(window, At(window, Find(panel, "TimelineZoomIn"), .5));
            Assert.Equal(new TimelineRange(100, 25, 50), model.Range);
            Click(window, At(window, ruler, .75));
            Assert.Equal(62.5, model.Position, 5);
            double? moved = null;
            strip.Moved += seconds => moved = seconds;
            Drag(window, At(window, strip, .25), At(window, strip, .5));
            Assert.Equal(13, moved!.Value, 5);
            Assert.Equal(62.5, model.Position, 5);
            Click(window, At(window, strip, .25));
            Assert.Equal(37.5, model.Position, 5);
            window.Height = 70;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(At(window, scene, 0).Y < window.ClientSize.Height);
            Assert.Equal(At(window, master, 0).X, At(window, ruler, 0).X);
            Assert.True(model.Range.Span < model.Range.Duration);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PreviewZoomChangesTheActualSkiaViewAndResetRestoresFit()
    {
        var model = new PlaybackViewModel();
        model.Configure(ProjectDocument.CreateDefault("预览"), 120);
        var view = new SkiaFrameView();
        var preview = new PreviewPanel(model, view);
        var window = new Window { Width = 430, Height = 210, Content = preview };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Click(window, At(window, Find(preview, "PreviewZoomIn"), .5));
            Assert.True(Assert.IsType<MatrixTransform>(view.RenderTransform).Matrix.M11 > 1);
            Click(window, At(window, Find(preview, "PreviewFit"), .5));
            Assert.Equal(Matrix.Identity, Assert.IsType<MatrixTransform>(view.RenderTransform).Matrix);
            window.MouseWheel(At(window, view, .42), new(0, 1));
            Assert.True(Assert.IsType<MatrixTransform>(view.RenderTransform).Matrix.M22 > 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void BothWorkbenchSizesExposeThePreviewAndTimelineControls()
    {
        var folder = Directory.CreateTempSubdirectory();
        var window = new StudioHost(folder.FullName).Create();
        try
        {
            window.Show();
            foreach (var size in new[] { new Size(740, 480), new Size(1340, 820) })
            {
                window.Width = size.Width;
                window.Height = size.Height;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("VISUAL_MUSIC_TIMELINE_CAPTURE") is { } folderPath)
                {
                    frame.Save(Path.Combine(folderPath, $"timeline-{size.Width}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                }
                var timeline = window.GetVisualDescendants().OfType<TimelinePanel>().Single();
                var preview = window.GetVisualDescendants().OfType<PreviewPanel>().Single();
                Assert.True(preview.Bounds.Height > 34 && timeline.Bounds.Height > 34);
                foreach (var button in new[] { Find(timeline, "TimelinePlay"), Find(timeline, "TimelineZoomIn"),
                             Find(preview, "PreviewPlay"), Find(preview, "PreviewFit") })
                {
                    var bar = button.GetVisualAncestors().OfType<TransportBar>().Single();
                    var left = button.TranslatePoint(default, bar)!.Value.X;
                    Assert.InRange(left, 0, bar.Bounds.Width - button.Bounds.Width);
                    Assert.True(button.IsEffectivelyVisible && button.Bounds.Width > 0);
                }
            }
        }
        finally
        {
            window.Close();
            folder.Delete(true);
        }
    }

    [Fact]
    public void FrameStepAndTimecodeSupportFractionalRatesAndHours()
    {
        var model = new PlaybackViewModel();
        model.Configure(new("纵向", 1080, 1920, new(30000, 1001)), 5400);
        model.SeekRequested += model.SetPosition;
        model.SetPosition(1001);
        model.Step(1);
        Assert.Equal(30001d * 1001 / 30000, model.Position, 8);
        model.Step(-1);
        Assert.Equal(1001, model.Position, 8);
        Assert.Equal("01:05:01.125", TimelineRange.Format(3901.125));
    }

    private static Button Find(Control parent, string name) =>
        parent.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);

    private static Point At(Window window, Control view, double fraction) =>
        view.TranslatePoint(new(view.Bounds.Width * fraction, view.Bounds.Height / 2), window)!.Value;

    private static void Click(Window window, Point p)
    {
        window.MouseMove(p);
        window.MouseDown(p, MouseButton.Left);
        window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
