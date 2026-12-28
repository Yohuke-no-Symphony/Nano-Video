using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineNavigationTests
{
    [Theory]
    [InlineData(.4)]
    [InlineData(90)]
    [InlineData(5400)]
    public void FitAndPanReserveEditingSpaceWithoutExtendingPlayback(double duration)
    {
        var model = new PlaybackViewModel();
        model.Configure(ProjectDocument.CreateDefault("剪辑"), duration);
        model.SeekRequested += model.SetPosition;
        var fit = model.Range;
        Assert.Equal(90, fit.Pixel(duration, 100), 8);
        foreach (var factor in new[] { 1d, 2, 10000 })
        {
            var view = fit.Zoom(factor, duration / 2).Pan(duration);
            Assert.Equal(50, view.Pixel(duration, 100), 8);
            Assert.Equal(0, view.Pan(-duration).Start);
            model.Range = view;
            model.Seek(view.At(1));
            Assert.Equal(duration, model.Position);
            Assert.Equal(duration, model.Range.Duration);
            Assert.Equal(view, model.Range);
            model.Fit();
            Assert.Equal(fit, model.Range);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public void MidiClipsBeyondPlaybackRemainReachable(double playbackDuration)
    {
        var midi = new Clip(Guid.NewGuid(), "音符", ClipKind.Midi, 60, 30);
        var track = new Track(Guid.NewGuid(), "谱面", TrackKind.Standard) { Clips = [midi] };
        var document = ProjectDocument.CreateDefault("谱面") with { Sequence = new() { Tracks = [track] } };
        var model = new PlaybackViewModel();
        model.Editor.Show(document);
        model.Configure(document, playbackDuration);
        model.SeekRequested += model.SetPosition;
        model.Seek(90);
        Assert.Equal(playbackDuration, model.Position);
        Assert.Equal(playbackDuration, model.Range.Duration);
        Assert.Equal(90, model.Editor.Range.Pixel(midi.End, 100), 6);
        model.Zoom(2);
        model.Range = model.Range.Pan(100);
        Assert.Equal(50, model.Editor.Range.Pixel(midi.End, 100), 6);
        model.Fit();
        Assert.Equal(90, model.Editor.Range.Pixel(midi.End, 100), 6);
    }

    [AvaloniaFact]
    public void TopOverviewPansAndResizesWithoutSeekingOrEditing()
    {
        var model = new PlaybackViewModel();
        var document = ProjectDocument.CreateDefault("选段") with { Range = new(30, 120) };
        model.Configure(document, 90);
        model.Editor.Show(document);
        model.SetPosition(15);
        model.SeekRequested += _ => Assert.Fail("小地图不能触发跳转。");
        model.Editor.Edited += _ => Assert.Fail("导航不能修改工程。");
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 1066, Height = 280, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var map = panel.GetVisualDescendants().OfType<TimelineMinimap>().Single();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            Point Map(double fraction) => map.TranslatePoint(new(map.Bounds.Width * fraction, map.Bounds.Height / 2), window)!.Value;
            Assert.Equal(ruler.TranslatePoint(default, window)!.Value.X, Map(0).X);
            Assert.Equal(ruler.Bounds.Width, map.Bounds.Width);
            Assert.True(Map(0).Y < ruler.TranslatePoint(default, window)!.Value.Y);
            Assert.Same(map, window.InputHitTest(Map(.5)));

            Drag(window, Map(100d / 140), Map(.4));
            Assert.Equal(0, model.Range.Start);
            Assert.Equal(45, model.Range.Span, 6);
            Drag(window, Map(.2), Map(.4));
            Assert.Equal(22.5, model.Range.Start, 6);
            Assert.Equal(52.5, model.Editor.Range.Start, 6);
            Drag(window, Map(.2), Map(.3));
            Assert.Equal(67.5, model.Range.At(1), 6);
            Assert.True(model.Range.Span < 45);
            Drag(window, Map(.85), Map(.85));
            Assert.Equal(90, model.Range.At(.5), 6);
            var left = model.Range.Start / model.Range.Extent;
            Drag(window, Map(left), Map(.9));
            Assert.Equal(.9, model.Range.Start / model.Range.Extent, 6);
            Assert.Equal(90, model.Range.At(.5), 6);
            Assert.Equal(15, model.Position);
            Assert.Same(document, model.Editor.Document);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void OverviewProjectsTrackRowsAndPlayheadRelativeToTheSelection()
    {
        var model = new PlaybackViewModel();
        var document = ProjectDocument.CreateDefault("选段") with { Range = new(30, 120) };
        model.Configure(document, 90);
        model.Editor.Show(document);
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 926, Height = 280, Content = panel };
        try
        {
            window.Show();
            using var empty = Capture();
            var map = panel.GetVisualDescendants().OfType<TimelineMinimap>().Single();
            var origin = map.TranslatePoint(default, window)!.Value;
            SKColor Sample(SKBitmap image, double time, int y) => image.GetPixel(
                (int)(origin.X + map.Bounds.Width * time / model.Range.Extent), (int)origin.Y + y);
            var visual = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
            {
                Clips = [new(Guid.NewGuid(), "镜头", ClipKind.Image, 40, 10)]
            };
            var audio = new Track(Guid.NewGuid(), "音频", TrackKind.Standard)
            {
                Clips = [new(Guid.NewGuid(), "声音", ClipKind.Audio, 70, 10)]
            };
            model.Editor.Show(document with { Sequence = new() { Tracks = [visual, audio] } });
            using var populated = Capture();
            Assert.NotEqual(Sample(empty, 15, 6), Sample(populated, 15, 6));
            Assert.Equal(Sample(empty, 15, 16), Sample(populated, 15, 16));
            Assert.Equal(Sample(empty, 45, 6), Sample(populated, 45, 6));
            Assert.NotEqual(Sample(empty, 45, 16), Sample(populated, 45, 16));
            model.SetPosition(60);
            using var playing = Capture();
            Assert.NotEqual(Sample(populated, 60, 6), Sample(playing, 60, 6));
            Assert.Equal(Sample(populated, 15, 6), Sample(playing, 15, 6));
        }
        finally
        {
            window.Close();
        }

        SKBitmap Capture()
        {
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            using var stream = new MemoryStream();
            frame.Save(stream, PngBitmapEncoderOptions.Default);
            stream.Position = 0;
            return SKBitmap.Decode(stream);
        }
    }

    [AvaloniaFact]
    public void WheelAndFitShareTheOverviewRangeAndTheTailAcceptsClipEdits()
    {
        var clip = new Clip(Guid.NewGuid(), "结尾", ClipKind.Image, 80, 10);
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("末尾") with { Sequence = new() { Tracks = [track] } };
        var model = new PlaybackViewModel();
        model.Configure(document, 90);
        model.Editor.Show(document);
        var edits = new List<ProjectDocument>();
        model.Editor.Edited += edits.Add;
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 926, Height = 240, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var map = panel.GetVisualDescendants().OfType<TimelineMinimap>().Single();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var fit = panel.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "TimelineFit");
            var center = map.TranslatePoint(new(map.Bounds.Width / 2, map.Bounds.Height / 2), window)!.Value;
            window.MouseWheel(center, new(0, -1));
            Assert.Equal(10, model.Range.Start, 6);
            Assert.True(fit.IsEnabled);
            var button = fit.TranslatePoint(new(fit.Bounds.Width / 2, fit.Bounds.Height / 2), window)!.Value;
            Drag(window, button, button);
            Assert.Equal(0, model.Range.Start);
            Assert.False(fit.IsEnabled);
            window.MouseWheel(center, new(-10, 0));
            Assert.Equal(40, model.Range.Start, 6);
            Assert.Empty(edits);
            Point At(double fraction) => board.TranslatePoint(new(TimelineBoard.HEADER + fraction * map.Bounds.Width, 19), window)!.Value;
            Drag(window, At(.45), At(.65));
            var moved = Assert.Single(edits).Sequence.Tracks.Single().Clips.Single();
            Assert.Equal(100, moved.Start, 6);
            Assert.Equal(110, moved.End, 6);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void NarrowThumbRemainsDraggableAndSwitchingDocumentsCancelsCapture()
    {
        var model = new PlaybackViewModel();
        var document = ProjectDocument.CreateDefault("长片");
        model.Configure(document, 7200);
        model.Editor.Show(document);
        model.Zoom(10000);
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 620, Height = 140, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var thumb = panel.GetVisualDescendants().OfType<TimelineMinimapThumb>().Single();
            var from = thumb.TranslatePoint(thumb.Viewport.Center, window)!.Value;
            var to = from.WithX(from.X + thumb.Bounds.Width - thumb.Viewport.Width);
            Drag(window, from, to);
            Assert.Equal(1, model.Range.Span);
            Assert.Equal(7200, model.Range.At(.5), 6);
            window.MouseDown(to, MouseButton.Left);
            model.Editor.Show(ProjectDocument.CreateDefault("新片"));
            model.Configure(model.Editor.Document, 18);
            window.MouseMove(from);
            window.MouseUp(from, MouseButton.Left);
            Assert.Equal(new TimelineRange(18, 0, 20), model.Range);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
    }
}
