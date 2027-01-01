using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelinePlaybackRefreshTests
{
    [AvaloniaFact]
    public void ChannelOverlayTracksSubframeValuesAndKeysWithoutInterceptingInput()
    {
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 10)
        {
            Curves = [new("Opacity", [new(0, 0), new(1, 1)])]
        };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Playback", 100, 100, new(30)) { Sequence = new() { Tracks = [track] } };
        var model = new PlaybackViewModel();
        model.Configure(document, 10);
        var editor = model.Editor;
        editor.Show(document);
        editor.ToggleExpanded(track.Id);
        editor.ToggleExpanded(clip.Id);
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 900, Height = 500, Content = panel };
        try
        {
            window.Show();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var values = board.GetVisualChildren().OfType<TimelineChannelValues>().Single();
            Assert.False(values.IsHitTestVisible);
            model.Playing = true;
            using var first = window.CaptureRenderedFrame();
            Assert.Equal(board.HeaderWidth, values.Bounds.Width);
            var row = editor.Rows.Single(row => row.Clip?.Id == clip.Id && row.Property == "Opacity");
            var center = board.TranslatePoint(new Point(board.HeaderWidth - 14, row.Top + row.Height / 2), window)!.Value;
            var atKey = Pixels(0);
            var afterKey = Pixels(.005);
            Assert.NotEqual(atKey.Key, afterKey.Key);
            var later = Pixels(.015);
            Assert.Equal(afterKey.Key, later.Key);
            Assert.NotEqual(afterKey.Value, later.Value);
            editor.ToggleExpanded(clip.Id);
            Assert.False(board.HasVisibleChannels);
            var collapsed = Pixels(.02);
            Assert.NotEqual(later.Key, collapsed.Key);
            var stillCollapsed = Pixels(.3);
            Assert.Equal(collapsed.Key, stillCollapsed.Key);
            Assert.Equal(collapsed.Value, stillCollapsed.Value);

            (SKColor[] Value, SKColor[] Key) Pixels(double seconds)
            {
                model.SetPosition(seconds);
                using var frame = window.CaptureRenderedFrame();
                using var stream = new MemoryStream();
                frame!.Save(stream, PngBitmapEncoderOptions.Default);
                using var bitmap = SKBitmap.Decode(stream.ToArray());
                SKColor[] Region(int start, int width) =>
                    [.. from y in Enumerable.Range((int)center.Y - 8, 16)
                        from x in Enumerable.Range((int)center.X + start, width)
                        select bitmap.GetPixel(x, y)];
                return (Region(-64, 49), Region(-8, 16));
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task InspectorReusesFrameUntilAResultOrRevisionChanges()
    {
        var folder = Directory.CreateTempSubdirectory("nv-refresh-");
        try
        {
            var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 2)
            {
                Shape = new(),
                Drivers = new() { ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 }] }
            };
            var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
            var document = new ProjectDocument("Refresh", 100, 100, new(30)) { Sequence = new() { Tracks = [track] } };
            var file = ProjectCreationService.Create(folder.FullName, document);
            using var renderer = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
            var model = new PlaybackViewModel();
            model.Configure(file.Document, renderer.Duration);
            var editor = model.Editor;
            editor.Show(file.Document);
            editor.Pipeline = renderer;
            var notifications = 0;
            editor.ResultsChanged += () => notifications++;
            editor.FrameReady(renderer);
            var first = editor.Properties(true);
            for (var i = 1; i <= 60; i++)
            {
                model.SetPosition(i * .0001);
                editor.FrameReady(renderer);
            }
            Assert.Equal(1, notifications);
            Assert.Same(first, editor.Properties(true));
            var inputs = renderer.PropertyInputs(file.Document);
            inputs.RecordEvaluation(new(0), true);
            editor.FrameReady(renderer);
            var late = editor.Properties(true);
            Assert.Equal(2, notifications);
            Assert.NotSame(first, late);
            var next = new ComponentFrame(1d / 30);
            inputs.RecordEvaluation(next, true);
            editor.FrameReady(renderer);
            Assert.Equal(2, notifications);
            Assert.Same(late, editor.Properties(true));
            inputs.RecordEvaluation(new(0), true);
            editor.FrameReady(renderer);
            Assert.Equal(3, notifications);
            Assert.NotSame(late, editor.Properties(true));
            model.SetPosition(1d / 30);
            editor.FrameReady(renderer);
            Assert.Equal(4, notifications);
            // A read between two display pulses may see a temporary replacement at the same time.
            model.SetPosition(0);
            editor.Properties(true);
            inputs.RecordEvaluation(new(1d / 30), true);
            model.SetPosition(1d / 30);
            var intermediate = editor.Properties(true);
            inputs.RecordEvaluation(next, true);
            editor.FrameReady(renderer);
            Assert.Equal(5, notifications);
            var nextFrame = editor.Properties(true);
            Assert.NotSame(intermediate, nextFrame);
            Assert.True(renderer.TryUpdateVisuals(file.Document));
            editor.FrameReady(renderer);
            Assert.Equal(6, notifications);
            Assert.NotSame(nextFrame, editor.Properties(true));
            editor.FrameReady(renderer, 1);
            editor.FrameReady(renderer, 1);
            Assert.Equal(7, notifications);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public void ScriptPositionDeduplicationKeepsExactMovesInputAndRequestedRepaints()
    {
        var reads = 0;
        using var window = new EditorWindowSession("Test", Guid.NewGuid(), null, () =>
        {
            reads++;
            return null;
        }, (_, _, _) => Task.CompletedTask);
        for (var i = 0; i < 60; i++)
        {
            window.RefreshPosition(.001);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal(1, reads);
        window.RefreshPosition(.0011);
        window.Post(new("change", "input"));
        window.RefreshPosition(.0012);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(4, reads);
        window.Refresh();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(5, reads);
        window.Invalidate();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(6, reads);
        window.RefreshPosition(.0012, 1);
        Dispatcher.UIThread.RunJobs();
        window.RefreshPosition(.0012, 2);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(8, reads);
    }
}
