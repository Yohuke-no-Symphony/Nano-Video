using Avalonia;
using Avalonia.Headless.XUnit;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineKeyPerformanceTests
{
    [AvaloniaFact]
    public void ZoomedCurveReusesFullScaleAndVisitsOnlyVisibleKeysAfterLogarithmicSearch()
    {
        var curve = new AnimationCurve("Opacity", Enumerable.Range(0, 100_000)
            .Select(i => new Keyframe(i, i * .5)).ToArray());
        var metrics = TimelineDrawing.Metrics(curve);
        Assert.Equal((0d, 49_999.5), metrics.Values);
        Assert.True(metrics.Ordered);
        var range = new TimelineRange(100_000, 90_000, 10);
        var visits = 0;
        double Pixel(Keyframe key)
        {
            visits++;
            return range.Pixel(key.Time, 1000);
        }
        var (first, end) = TimelineDrawing.KeyWindow(curve.Keys, 0, 1000, Pixel, metrics.Ordered);
        Assert.Equal((90_000, 90_011), (first, end));
        for (var i = first; i < end; i++)
        {
            Assert.InRange(Pixel(curve.Keys[i]), 0, 1000);
        }
        Assert.InRange(visits, 11, 11 + 2 * 17 + 2);
        Assert.Same(metrics, TimelineDrawing.Metrics(curve with { Property = "Scale" }));
        var edited = curve with { Keys = [new(1, -1), new(2, 2)] };
        Assert.Equal((-1d, 3d), TimelineDrawing.ValueRange(edited));
        Assert.Same(metrics, TimelineDrawing.Metrics(curve));
    }

    [AvaloniaFact]
    public void KeyWindowMatchesFullScanForSampleZoomRepeatedEdgesAndUnsortedPreviews()
    {
        VideoTime origin = 12_345.6789;
        var range = new TimelineRange(20_000, origin + 0.3, 1d / 48_000);
        double X(Keyframe key) => TimelineBoard.HEADER + range.Pixel(origin + key.Time, 837.5);
        var keys = new Keyframe[]
        {
            new(.1, -4), new(.3, 0), new(.3, 1), new(.3 + 1d / 96_000, 2),
            new(.3 + 1d / 48_000, 3), new(.3 + 1d / 48_000, 4), new(.9, 10)
        };
        var left = X(keys[1]);
        var right = X(keys[^2]);
        void Check(Keyframe[] input, bool ordered)
        {
            var metrics = TimelineDrawing.Metrics(new("Opacity", input));
            Assert.Equal(ordered, metrics.Ordered);
            var (first, end) = TimelineDrawing.KeyWindow(input, left, right, X, metrics.Ordered);
            bool Visible(Keyframe key) => X(key) >= left && X(key) <= right;
            Assert.Equal(input.Where(Visible), input[first..end].Where(Visible));
            Assert.Equal(ordered ? (1, 6) : (0, input.Length), (first, end));
        }
        Check(keys, true);
        Check([keys[4], keys[0], keys[6], keys[1]], false);
        var summary = keys.Select(k => k.Time).Distinct().Order().ToArray();
        Assert.Equal((1, 4), TimelineDrawing.KeyWindow(summary, left, right,
            time => TimelineBoard.HEADER + range.Pixel(origin + time, 837.5)));
    }

    [AvaloniaFact]
    public void PlaybackRedrawsChannelsOnlyWhenTheirRowsIntersectTheViewport()
    {
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 10);
        var tracks = Enumerable.Range(0, 200).Select(i => new Track(Guid.NewGuid(), $"Track {i}", TrackKind.Standard)
        {
            Clips = [clip with { Id = Guid.NewGuid() }]
        }).ToArray();
        var document = ProjectDocument.CreateDefault("Scroll") with { Sequence = new() { Tracks = tracks } };
        var model = new PlaybackViewModel();
        model.Configure(document, 10);
        var editor = model.Editor;
        editor.Show(document);
        var track = tracks[100];
        editor.ToggleExpanded(track.Id);
        editor.ToggleExpanded(track.Clips[0].Id);
        var board = new TimelineBoard(editor);
        board.Measure(new Size(900, 220));
        board.Arrange(new Rect(0, 0, 900, 220));
        var channels = editor.Rows.Where(r => r.Property is not null).ToArray();
        Assert.True(editor.HasChannels);
        Assert.False(board.HasVisibleChannels);
        board.Offset = channels[0].Top - board.Bounds.Height;
        Assert.False(board.HasVisibleChannels);
        board.Offset += .5;
        Assert.True(board.HasVisibleChannels);
        board.Offset = channels[^1].Top + channels[^1].Height - .5;
        Assert.True(board.HasVisibleChannels);
        board.Offset += .5;
        Assert.False(board.HasVisibleChannels);
    }
}
