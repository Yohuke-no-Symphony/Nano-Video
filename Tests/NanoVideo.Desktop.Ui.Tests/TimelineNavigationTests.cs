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
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineNavigationTests
{
    [Fact]
    public void SampleZoomAndOverviewHandlesShareLimitsAndKeepTheAnchor()
    {
        const double ANCHOR = 7112.125;
        const double WIDTH = 1200;
        var view = new TimelineRange(7200, ANCHOR - .5, 1);
        var detail = view.Zoom(40, ANCHOR);
        Assert.Equal(.025, detail.Span, 10);
        Assert.Equal(WIDTH / 2, detail.Pixel(ANCHOR, WIDTH), 6);
        Assert.Equal(WIDTH / 2 + 1, detail.Pixel(ANCHOR + 1d / AudioMix.SAMPLE_RATE, WIDTH), 6);
        var closest = detail.Zoom(1e6, ANCHOR);
        Assert.Equal(1d / AudioMix.SAMPLE_RATE, closest.Span, 12);
        Assert.Equal(ANCHOR, closest.At(.5), 10);
        Assert.Equal(closest.Span, detail.ResizeEdge(false, -1).Span);
        Assert.Equal(closest.Span, detail.ResizeEdge(true, 1).Span);
        Assert.Equal(7200, closest.Pan(200).At(.5), 9);
        Assert.InRange(TimelineRuler.Step(closest, WIDTH), 1e-6, 5e-6);
        Assert.Equal("01:05:01.125678", TimelineRange.Format(3901.125678, microseconds: true));
        Assert.Equal("01:05:01.125679", TimelineRange.Format(3901.125679, microseconds: true));
    }

    [AvaloniaFact]
    public void DeepZoomKeepsRulerGridAndLongClipAlignedInsideFractionalSelection()
    {
        var empty = new Track(Guid.NewGuid(), "标尺", TrackKind.Standard);
        var image = new Track(Guid.NewGuid(), "长片", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "画面", ClipKind.Image, 0, 7300)]
        };
        var region = new TimelineMarker(Guid.NewGuid(), "范围", 0, MarkerKind.Region) { Duration = 7300 };
        var document = ProjectDocument.CreateDefault("非整秒选段") with
        {
            Range = new(30.1234567, 7230.1234567),
            Sequence = new() { Tracks = [empty, image], Markers = [region] }
        };
        var model = new PlaybackViewModel();
        model.Configure(document, 7200);
        model.Editor.Show(document);
        model.Range = new TimelineRange(7200, 7100.124, 1).Zoom(1e8, 7100.624);
        var panel = new TimelinePanel(model);
        var window = new Window { Width = TimelineBoard.HEADER + 1200, Height = 300, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            using var stream = new MemoryStream();
            frame.Save(stream, PngBitmapEncoderOptions.Default);
            stream.Position = 0;
            using var pixels = SKBitmap.Decode(stream);
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var markers = panel.GetVisualDescendants().OfType<MarkerStrip>().Single();
            var start = ruler.TranslatePoint(default, window)!.Value;
            var top = board.TranslatePoint(default, window)!.Value.Y;
            var step = TimelineRuler.Step(model.Range, ruler.Bounds.Width);
            var tick = Math.Round(model.Range.At(.5) / step) * step;
            var relativeX = model.Range.Pixel(tick, ruler.Bounds.Width);
            var absoluteX = model.Editor.Range.Pixel(tick + document.Range.Start, ruler.Bounds.Width);
            Assert.InRange(Math.Abs(relativeX - absoluteX), 0, .01);
            var x = (int)(start.X + relativeX);
            var rulerY = (int)(start.Y + ruler.Bounds.Height - 8);
            var gridY = (int)top + 30;
            Assert.True(pixels.GetPixel(x, rulerY).Blue > pixels.GetPixel(x - 2, rulerY).Blue);
            Assert.True(pixels.GetPixel(x, gridY).Blue > pixels.GetPixel(x - 2, gridY).Blue);
            var markerTop = (int)markers.TranslatePoint(default, window)!.Value.Y;
            Assert.True(pixels.GetPixel(x, markerTop + 12).Green > pixels.GetPixel(x, markerTop).Green);
            var clipY = (int)(top + model.Editor.Rows[1].Top + 32);
            Assert.True(pixels.GetPixel(x, clipY).Blue > pixels.GetPixel(x, gridY).Blue);
            Assert.Equal(pixels.GetPixel(x, clipY), pixels.GetPixel((int)start.X + 5, clipY));
            Assert.Equal(pixels.GetPixel(x, clipY), pixels.GetPixel((int)(start.X + ruler.Bounds.Width) - 5, clipY));
            var pointer = new Point(start.X + ruler.Bounds.Width / 4, clipY);
            var anchor = model.Range.At(.25);
            window.MouseWheel(pointer, new(0, -1), RawInputModifiers.Control);
            Assert.Equal(model.Range.MinimumSpan * 1.4, model.Range.Span, 12);
            Assert.Equal(anchor, model.Range.At(.25), 10);
            window.MouseWheel(pointer, new(0, 1), RawInputModifiers.Meta);
            Assert.Equal(model.Range.MinimumSpan, model.Range.Span, 12);
            Assert.Equal(anchor, model.Range.At(.25), 10);
        }
        finally
        {
            window.Close();
        }
    }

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
            Assert.Equal(duration, model.Position.TotalSeconds);
            Assert.Equal(duration, model.Range.Duration.TotalSeconds);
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
        Assert.Equal(playbackDuration, model.Position.TotalSeconds);
        Assert.Equal(playbackDuration, model.Range.Duration.TotalSeconds);
        Assert.Equal(90, model.Editor.Range.Pixel(midi.End, 100), 6);
        model.Zoom(2);
        model.Range = model.Range.Pan(100);
        Assert.Equal(50, model.Editor.Range.Pixel(midi.End, 100), 6);
        model.Fit();
        Assert.Equal(90, model.Editor.Range.Pixel(midi.End, 100), 6);
    }

    [AvaloniaFact]
    public void MiddleDragMovesTheTimelineViewportWithoutSeekingSelectingOrEditing()
    {
        var clip = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 0, 50);
        var tracks = Enumerable.Range(0, 10).Select(i => new Track(Guid.NewGuid(), $"Track {i}", TrackKind.Standard)).ToArray();
        tracks[0] = tracks[0] with { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("平移") with { Sequence = new() { Tracks = tracks } };
        var model = new PlaybackViewModel();
        model.Configure(document, 50);
        model.Editor.Show(document);
        model.Editor.Select(new(tracks[0].Id, clip.Id));
        model.Range = new(50, 10, 20);
        model.SeekRequested += _ => Assert.Fail("平移不能跳转。");
        model.Editor.Edited += _ => Assert.Fail("平移不能编辑。");
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 1066, Height = 280, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var markers = panel.GetVisualDescendants().OfType<MarkerStrip>().Single();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            foreach (var target in new Control[] { ruler, markers, board })
            {
                var range = model.Range;
                var start = ruler.TranslatePoint(new(ruler.Bounds.Width / 2, 0), window)!.Value
                    .WithY(target.TranslatePoint(new(0, 10), window)!.Value.Y);
                var end = start - new Vector(ruler.Bounds.Width / 10, 30);
                window.MouseDown(start, MouseButton.Middle);
                window.MouseMove((start + end) / 2);
                window.MouseMove(end);
                window.MouseUp(end, MouseButton.Middle);
                Assert.Equal(range.Start + 2, model.Range.Start, 5);
                Assert.Equal(range.Span, model.Range.Span);
                Assert.Equal(target == board ? 30 : 0, panel.ScrollOffset);
                Assert.Equal(clip.Id, model.Editor.Selection.ClipId);
            }
        }
        finally
        {
            window.Close();
        }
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
            Drag(window, Map(.4), Map(.5), MouseButton.Middle);
            Assert.Equal(11.25, model.Range.Start, 6);
            Assert.Equal(45, model.Range.Span, 6);
            Drag(window, Map(.5), Map(.4), MouseButton.Middle);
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
            Assert.Equal(model.Range.MaximumSpan / 10000, model.Range.Span, 10);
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

    [AvaloniaFact]
    public void OnlyRulerGesturesSeekAndEveryCaptureEndsOnce()
    {
        var clip = new Clip(Guid.NewGuid(), "波形", ClipKind.Audio, 12, 3);
        var track = new Track(Guid.NewGuid(), "声音", TrackKind.Standard) { Clips = [clip] };
        var marker = new TimelineMarker(Guid.NewGuid(), "节奏", 17, MarkerKind.Chapter);
        var document = ProjectDocument.CreateDefault("选段") with
        {
            TimelineId = Guid.NewGuid(), Range = new(10, 40),
            Sequence = new() { Tracks = [track], Markers = [marker] }
        };
        var model = new PlaybackViewModel();
        model.Configure(document, 30);
        model.SetPosition(10);
        model.Zoom(1.25);
        var editor = model.Editor;
        editor.Show(document);
        editor.Edited += editor.Show;
        var requests = new List<VideoTime>();
        var started = 0;
        var finished = 0;
        model.SeekRequested += requests.Add;
        model.ScrubStarted += () => started++;
        model.ScrubFinished += () => finished++;
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 1000, Height = 350, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var markers = panel.GetVisualDescendants().OfType<MarkerStrip>().Single();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            Point At(Control control, double time, double y = 10) => control.TranslatePoint(
                new(editor.Range.Pixel(time, ruler.Bounds.Width) + (control == board ? TimelineBoard.HEADER : 0), y), window)!.Value;
            IPointer? captured = null;
            ruler.AddHandler(InputElement.PointerMovedEvent, (_, e) => captured = e.Pointer, handledEventsToo: true);
            editor.Select(new(track.Id, clip.Id));
            Drag(window, At(board, 30), At(board, 30));
            Assert.Equal(default, editor.Selection);
            window.KeyPress(Key.M, RawInputModifiers.None, PhysicalKey.M, null);
            Assert.Contains(editor.Sequence.Markers, item => item.Start == 20 && item.Kind == MarkerKind.Point);
            Drag(window, At(markers, 17), At(markers, 17));
            window.MouseDown(At(markers, 17), MouseButton.Left);
            window.MouseMove(At(markers, 19));
            window.MouseMove(At(markers, 17));
            window.MouseUp(At(markers, 17), MouseButton.Left);
            Assert.Contains(marker, editor.Sequence.Markers);
            Drag(window, At(markers, 30), At(ruler, 13));
            Drag(window, At(board, 30, 110), At(ruler, 11));
            Assert.Contains(clip.Id, editor.SelectedClips);
            model.Playing = true;
            Drag(window, At(board, 30), At(ruler, 31));
            Drag(window, At(board, 13), At(board, 13));
            Assert.True(model.Playing);
            Assert.Equal(10, model.Position);
            Assert.Empty(requests);
            Assert.Equal((0, 0), (started, finished));

            window.MouseDown(At(ruler, 16), MouseButton.Left);
            window.MouseMove(At(board, 21));
            window.MouseMove(At(ruler, 18));
            window.MouseUp(At(board, 22), MouseButton.Left);
            Assert.Equal((1, 1), (started, finished));
            Assert.Equal(12, requests[^1], 6);
            Assert.Contains(requests, value => Math.Abs(value - 11) < 1e-6);
            window.MouseDown(At(ruler, 25), MouseButton.Left);
            window.MouseMove(At(board, 22));
            Assert.NotNull(captured);
            captured.Capture(null);
            window.MouseUp(At(board, 30), MouseButton.Left);
            Assert.Equal((2, 2), (started, finished));
            window.MouseDown(At(ruler, 14), MouseButton.Left);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(At(board, 30), MouseButton.Left);
            Assert.Equal((3, 3), (started, finished));
            window.MouseDown(At(ruler, 16), MouseButton.Left);
            editor.Show(document with { TimelineId = Guid.NewGuid() });
            window.MouseUp(At(board, 30), MouseButton.Left);
            Assert.Equal((4, 4), (started, finished));
            Assert.Equal(6, requests[^1], 6);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void EmptyTrackIsAPasteDestinationAndMarqueeOnlyCommitsOnRelease()
    {
        var a = new Clip(Guid.NewGuid(), "A", ClipKind.Shape, 2, 2);
        var b = new Clip(Guid.NewGuid(), "B", ClipKind.Shape, 6, 2);
        var first = new Track(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [a] };
        var second = new Track(Guid.NewGuid(), "B", TrackKind.Standard) { Clips = [b] };
        var empty = new Track(Guid.NewGuid(), "空轨", TrackKind.Standard);
        var document = ProjectDocument.CreateDefault("框选") with
        {
            Sequence = new() { Tracks = [first, second, empty] }
        };
        var model = new PlaybackViewModel();
        model.Configure(document, 30);
        model.SetPosition(10);
        model.SeekRequested += _ => Assert.Fail("选择和粘贴不得触发定位。");
        var editor = model.Editor;
        editor.Show(document);
        editor.Edited += editor.Show;
        var board = new TimelineBoard(editor);
        var window = new Window { Width = 990, Height = 240, Content = board };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Point At(double time, double y) => new(TimelineBoard.HEADER +
                editor.Range.Pixel(time, board.Bounds.Width - TimelineBoard.HEADER), y);
            IPointer? pointer = null;
            board.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
            Drag(window, At(1, 6), At(9, 85));
            Assert.True(editor.SelectedClips.SetEquals([a.Id, b.Id]));
            window.MouseDown(At(13, 6), MouseButton.Left);
            window.MouseMove(At(3, 25));
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(At(3, 25), MouseButton.Left);
            Assert.True(editor.SelectedClips.SetEquals([a.Id, b.Id]));
            window.MouseDown(At(13, 6), MouseButton.Left);
            window.MouseMove(At(3, 25));
            Assert.NotNull(pointer);
            pointer.Capture(null);
            window.MouseUp(At(3, 25), MouseButton.Left);
            Assert.True(editor.SelectedClips.SetEquals([a.Id, b.Id]));
            Drag(window, At(9, 168), At(5, 9));
            Assert.Equal(b.Id, Assert.Single(editor.SelectedClips));
            editor.Copy();
            Drag(window, At(20, 110), At(20, 110));
            Assert.Equal(default, editor.Selection);
            editor.Delete();
            Assert.Same(document.Sequence, editor.Sequence);
            editor.Paste();
            Assert.Equal(10, Assert.Single(editor.Sequence.Tracks[2].Clips).Start);
            editor.PasteAt(empty.Id, 20);
            Assert.Equal(20, editor.Sequence.Tracks[2].Clips[1].Start);
            Assert.Equal(10, model.Position);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Drag(Window window, Point from, Point to, MouseButton button = MouseButton.Left)
    {
        window.MouseMove(from);
        window.MouseDown(from, button);
        window.MouseMove(to);
        window.MouseUp(to, button);
    }
}
