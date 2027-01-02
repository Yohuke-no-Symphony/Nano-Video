using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackFramesTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-playback-");

    [Theory]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    public async Task ReducedSceneUsesOnePixelGridEvenWhenZoomedOrRequiringFullInputs(int divisor, bool original)
    {
        var token = TestContext.Current.CancellationToken;
        var logical = new SKSizeI(65, 35);
        var document = new ProjectDocument("Output", logical.Width, logical.Height, new(60));
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
        var profile = new PreviewRender(divisor) { Exact = true };
        if (original)
        {
            profile.UseOriginal();
        }
        var size = new SKSizeI((logical.Width + divisor - 1) / divisor, (logical.Height + divisor - 1) / divisor);
        Assert.Equal(size, profile.OutputSize(logical));
        Assert.Equal(original ? logical : size, profile.RasterSize(logical));
        var request = new PreviewRequest(pipeline, new(0, document.FrameRate), token, 1, profile, null, 0, false);
        using var recorder = new SKPictureRecorder();
        using var ink = new SKPaint { Color = SKColors.Cyan, IsAntialias = true };
        using var text = new SKFont(SKTypeface.Default, 15);
        using var tile = new SKBitmap(4, 4);
        tile.Erase(new SKColor(80, 10, 30, 128));
        void Draw(SKCanvas target)
        {
            target.DrawBitmap(tile, SKRect.Create(0, 0, 49, 28));
            target.DrawText("Aa", 3, 18, SKTextAlign.Left, text, ink);
            target.DrawLine(1, 28, 64, 3, ink);
            target.DrawRect(41, 26, 3, 3, ink);
        }
        Draw(recorder.BeginRecording(SKRect.Create(logical.Width, logical.Height)));
        var frame = new PlaybackFrame(request, recorder.EndRecording());
        try
        {
            Assert.False(frame.CanPrecompose);
            using var raster = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
            raster.Canvas.Clear();
            raster.Canvas.Scale((float)size.Width / logical.Width, (float)size.Height / logical.Height);
            Draw(raster.Canvas);
            using var image = raster.Snapshot();
            using var expected = new SKBitmap(130, 70);
            using var actual = new SKBitmap(130, 70);
            using var reference = new SKCanvas(expected);
            reference.DrawImage(image, SKRect.Create(130, 70), new SKSamplingOptions(SKFilterMode.Linear));
            using var window = new SKCanvas(actual);
            window.Scale(2);
            for (var i = 0; i < 2; ++i)
            {
                window.Clear();
                frame.Draw(window, null);
                Assert.Equal(expected.Bytes, actual.Bytes);
            }
        }
        finally
        {
            frame.Release();
        }
    }

    [Fact]
    public async Task ResumeOwnsOnlyTheMatchingFullScrubRecordingAfterTheQueueIsCleared()
    {
        var token = TestContext.Current.CancellationToken;
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 3) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Scrub", 8, 8, new(60)) { Sequence = new() { Tracks = [track] } };
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
        var frames = new PlaybackFrames();
        var full = new PreviewRender { Exact = true, ReplayedFrames = 4 };
        var active = new PreviewRequest(pipeline, new(119, document.FrameRate), token, 5, full, null, 0, false)
        {
            InteractiveSeek = true
        };
        using var recorder = new SKPictureRecorder();
        recorder.BeginRecording(SKRect.Create(8, 8)).Clear(SKColors.Teal);
        frames.Enqueue(active, recorder.EndRecording(), 119d / 60);
        var sample = new PreviewSample(119, new());
        var next = new PreviewRequest(pipeline, active.Frame, token, 6, sample.Render, sample, 1, false)
        {
            ResumeFrom = 5, Slot = new(47, new(24))
        };
        try
        {
            Assert.Null(frames.CopyScrubFrame(next with { ResumeFrom = 4 }));
            Assert.Null(frames.CopyScrubFrame(next with { Frame = new(117, document.FrameRate) }));
            Assert.Null(frames.CopyScrubFrame(next with { Profile = new(4) }));
            Assert.Null(frames.CopyScrubFrame(next with { Profile = new() { Simplified = true } }));
            Assert.Null(frames.CopyScrubFrame(next with { Token = new(true) }));
            Assert.False(sample.ReusedScrub);
            using var copy = frames.CopyScrubFrame(next);
            Assert.NotNull(copy);
            frames.Clear();
            using var bitmap = new SKBitmap(8, 8);
            using var canvas = new SKCanvas(bitmap);
            canvas.DrawPicture(copy);
            Assert.Equal(SKColors.Teal, bitmap.GetPixel(4, 4));
            Assert.True(sample.ReusedScrub);
            Assert.Same(full, sample.Render);
        }
        finally
        {
            frames.Clear();
        }
    }

    [Fact]
    public async Task DrawReportsTheSelectedSlotEvenWhenTheClockCrossesARefreshBoundary()
    {
        var token = TestContext.Current.CancellationToken;
        var document = new ProjectDocument("Selection", 8, 8, new(60));
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
        var frames = new PlaybackFrames();
        var session = Guid.NewGuid();
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        try
        {
            for (var index = 0; index < 2; index++)
            {
                var sample = new PreviewSample(index, new()) { Session = session };
                var request = new PreviewRequest(pipeline, new(index, document.FrameRate), token, 3, sample.Render, sample, 1, false);
                using var recorder = new SKPictureRecorder();
                recorder.BeginRecording(SKRect.Create(8, 8)).Clear(index == 0 ? SKColors.Red : SKColors.Blue);
                frames.Enqueue(request, recorder.EndRecording(), 0);
            }
            Assert.Equal((0L, true), frames.PlaybackWindow(3, .014, .004));
            var draw = frames.Draw(canvas, null, 3, () => .019, trace: true);
            Assert.Equal(session, draw.Session);
            Assert.Equal(3, draw.Generation);
            Assert.Equal(1, draw.Slot);
            Assert.True(draw.LockStarted > 0 && draw.LockStarted <= draw.LockAcquired && draw.LockAcquired <= draw.Selected);
            Assert.Equal(SKColors.Blue, bitmap.GetPixel(4, 4));
            Assert.Null(frames.Draw(canvas, null, 2, () => .019, trace: true).Slot);
        }
        finally
        {
            frames.Clear();
        }
    }

    [Fact]
    public async Task GapHoldsLastDueFrameAndOldGenerationsCannotPresent()
    {
        var token = TestContext.Current.CancellationToken;
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 1) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Playback", 8, 8, new(60)) { Sequence = new() { Tracks = [track] } };
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
        var frames = new PlaybackFrames();
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        var count = 0;
        PreviewSample Add(int index, long generation, SKColor color, PreviewSlot? slot = null)
        {
            var profile = new PreviewRender();
            var sample = new PreviewSample(index, profile) { Presented = _ => count++ };
            var request = new PreviewRequest(pipeline, new(index, document.FrameRate), token, generation, profile, sample, 1, false);
            if (slot.HasValue)
            {
                request = request with { Slot = slot.Value };
            }
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(SKRect.Create(8, 8)).Clear(color);
            frames.Enqueue(request, recorder.EndRecording(), 0);
            return sample;
        }
        SKColor At(double seconds, long generation = 1)
        {
            canvas.Clear(SKColors.Transparent);
            frames.Draw(canvas, null, generation, () => seconds);
            return bitmap.GetPixel(4, 4);
        }
        try
        {
            var first = Add(0, 1, SKColors.Red);
            Add(3, 1, SKColors.Blue);
            Assert.Equal((0L, false), frames.PlaybackWindow(1, .035, .010));
            Assert.Equal((0L, true), frames.PlaybackWindow(1, .044, .010));
            Assert.Equal((3L, false), frames.PlaybackWindow(1, .05, .010));
            // A compositor clock check must not advance or release the queue before drawing.
            Assert.Equal((0L, 1), frames.Snapshot());
            Assert.Equal(SKColors.Red, At(0));
            Assert.Equal(SKColors.Red, At(.044));
            Assert.Equal(1, count);
            Assert.Equal(0d, first.FirstSelectionSeconds);
            Assert.Equal(.044, first.LastSelectionSeconds);
            Assert.Equal(0d, first.AudioSeconds);
            Assert.True(first.LastDrawStarted >= first.Completed);
            Assert.Equal(2, first.Draws);
            Assert.Equal(SKColors.Blue, At(.05));
            Add(1, 2, SKColors.Green);
            Assert.Null(frames.PlaybackWindow(1, .06, .010));
            Assert.Equal(-1, frames.PlaybackWindow(2, 0, 0)?.Slot);
            Assert.Equal(0, At(.06).Alpha);
            Assert.Equal(0, At(0, 2).Alpha);
            Assert.Equal(SKColors.Green, At(.02, 2));
            Assert.Equal(3, count);
            Add(0, 3, SKColors.Red, new(0, new(24)));
            Add(2, 3, SKColors.Blue, new(1, new(24)));
            // Source frame 2 exists at 33.3 ms but the second presentation window starts at 41.7 ms.
            Assert.Equal(0, frames.PlaybackWindow(3, .038, .01)?.Slot);
            Assert.Equal(1, frames.PlaybackWindow(3, 1d / 24, .01)?.Slot);
            Assert.True(frames.NeedsRefresh(.038, false));
            Assert.True(frames.NeedsRefresh(.038, true));
            Assert.Equal(SKColors.Red, At(.038, 3));
            Assert.False(frames.NeedsRefresh(.038, true));
            Assert.True(frames.NeedsRefresh(1d / 24, true));
            Assert.Equal(SKColors.Blue, At(1d / 24, 3));
            Assert.Equal(1, frames.PlaybackWindow(3, 1d / 24, .01)?.Slot);
            Assert.False(frames.NeedsRefresh(1, true));
        }
        finally
        {
            frames.Clear();
        }
    }

    [Fact]
    public void MagnifiedVectorsAndTransformedCanvasesKeepTheirDrawCommands()
    {
        Assert.True(PlaybackFrame.FitsCanvas(SKMatrix.Identity));
        Assert.True(PlaybackFrame.FitsCanvas(SKMatrix.CreateScale(.5f, .5f)));
        Assert.False(PlaybackFrame.FitsCanvas(SKMatrix.CreateScale(2, 1)));
        Assert.False(PlaybackFrame.FitsCanvas(SKMatrix.CreateScale(.5f, 2)));
        Assert.False(PlaybackFrame.FitsCanvas(SKMatrix.CreateSkew(.5f, .5f)));
    }

    [Fact]
    public async Task CompositorSkipsExpiredOrAlreadyDisplayedFramesAndReducedQuality()
    {
        var token = TestContext.Current.CancellationToken;
        var document = new ProjectDocument("Playback", 8, 8, new(60));
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        (PreviewRender? Profile, bool Scrubbing, bool Expected)[] profiles =
            [(null, false, true), (new(), false, true), (new(2), false, false), (new() { Simplified = true }, false, false),
             (null, true, false), (new(), true, false)];
        foreach (var (profile, scrubbing, expected) in profiles)
        {
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(SKRect.Create(8, 8)).Clear(SKColors.Blue);
            var slot = new PreviewSlot(2, new(60));
            var frame = new PlaybackFrame(new PreviewRequest(pipeline, new(2, document.FrameRate), token, 0, profile, null, 1, false)
                { InteractiveSeek = scrubbing, Slot = slot },
                recorder.EndRecording());
            try
            {
                Assert.Equal(expected, frame.CanPrecompose);
                Assert.Equal(expected, frame.CanQueueAt(Math.BitDecrement(slot.Seconds)));
                Assert.False(frame.CanQueueAt(slot.Seconds));
                Assert.False(frame.CanQueueAt(slot.Seconds + slot.Interval));
                Assert.False(frame.AwaitingDisplay);
                frame.Retain();
                try
                {
                    Assert.True(frame.AwaitingDisplay);
                    Assert.False(frame.Draw(canvas, null));
                    Assert.Equal(SKColors.Blue, bitmap.GetPixel(1, 1));
                    Assert.False(frame.AwaitingDisplay);
                }
                finally
                {
                    frame.Release();
                }
            }
            finally
            {
                frame.Release();
            }
        }
    }

    [Fact]
    public async Task ANewFutureFrameWakesTheWindowIfAnEarlierQueuedFrameIsNowDue()
    {
        var frames = new PlaybackFrames();
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        var rate = new FrameRate(60);
        var document = new ProjectDocument("Wake", 8, 8, rate);
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document),
            TestContext.Current.CancellationToken);
        PreviewSample Add(int index, double position, out bool wake)
        {
            var profile = new PreviewRender();
            var sample = new PreviewSample(index, profile);
            var request = new PreviewRequest(pipeline, new(index, rate), default, 1, profile, sample, 1, false);
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(SKRect.Create(8, 8)).Clear(SKColors.Blue);
            wake = frames.Enqueue(request, recorder.EndRecording(), position);
            return sample;
        }
        try
        {
            Add(0, 0, out _);
            frames.Draw(canvas, null, 1, () => 0);
            var missed = Add(1, 0, out var early);
            Assert.False(early);
            var due = Add(2, 0, out _);
            var future = Add(6, .040, out var wake);
            Assert.True(wake);
            Assert.Equal((2L, 1), frames.Snapshot());
            Assert.Equal("expired", missed.DiscardReason);
            frames.Draw(canvas, null, 1, () => .040);
            Assert.Equal(1, due.Draws);
            Assert.Equal(0, future.Draws);
            frames.Clear();
            Assert.Equal("cleared", future.DiscardReason);
            Assert.Null(due.DiscardReason);
        }
        finally
        {
            frames.Clear();
        }
    }

    [Fact]
    public async Task LastDueFrameRefreshesAndRetiresPreviousPictureAfterDrawing()
    {
        var token = TestContext.Current.CancellationToken;
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 1) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Playback", 8, 8, new(60)) { Sequence = new() { Tracks = [track] } };
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
        var frames = new PlaybackFrames();
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        SKPicture Add(int index, double position, Action<string>? presented = null)
        {
            var profile = new PreviewRender();
            var sample = new PreviewSample(index, profile) { Presented = presented };
            var request = new PreviewRequest(pipeline, new(index, document.FrameRate), token, 1, profile, sample, 1, false);
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(SKRect.Create(8, 8)).Clear(SKColors.Red);
            var picture = recorder.EndRecording();
            frames.Enqueue(request, picture, position);
            return picture;
        }
        try
        {
            var first = Add(0, 0);
            frames.Draw(canvas, null, 1, () => 0);
            var second = Add(1, 0, _ => Assert.NotEqual(IntPtr.Zero, first.Handle));
            frames.Draw(canvas, null, 1, () => 1d / 60);
            Assert.Equal(IntPtr.Zero, first.Handle);
            Assert.False(frames.NeedsRefresh(1d / 60, false));

            Add(2, 2d / 60);
            Assert.Equal(IntPtr.Zero, second.Handle);
            Assert.True(frames.NeedsRefresh(2d / 60, false));
            Assert.True(frames.NeedsRefresh(2d / 60, true));
            frames.Draw(canvas, null, 1, () => 2d / 60);
            Assert.False(frames.NeedsRefresh(2d / 60, true));
        }
        finally
        {
            frames.Clear();
        }
    }

    public void Dispose() => folder.Delete(true);
}
