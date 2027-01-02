using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class GpuResourceTraceTests
{
    [Fact]
    public void RecentEventsWrapWithoutLosingCumulativeCounts()
    {
        var trace = new GpuResourceTrace();
        for (var id = 1; id <= 1000; id++)
        {
            trace.Window(id, true);
            trace.Window(id, false);
        }
        var snapshot = trace.Snapshot();
        Assert.Equal(1000, snapshot.WindowBorrows);
        Assert.Equal(1000, snapshot.WindowReleases);
        Assert.Equal(2000, snapshot.EventCount);
        var events = trace.RecentEvents();
        Assert.InRange(events.Length, 2, 1999);
        Assert.Equal(1000, events[^1].TraceId);
        Assert.Equal("release", events[^1].Kind);
        Assert.Equal("borrow", events[^2].Kind);
        Assert.True(events[0].TraceId < events[^1].TraceId);
    }

    [GpuTextureFact]
    public async Task BudgetForOneSurfaceRecordsSynchronousSubmissionsAndTracksReusedStorage()
    {
        var info = new SKImageInfo(32, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(info.BytesSize, out var reason);
        Assert.True(session is not null, reason);
        Assert.Null(session.Trace);
        using (var frame = session.Submit(info, canvas => canvas.Clear(SKColors.Red)))
        {
            await frame.Ready;
            Assert.Equal(0, frame.TraceId);
        }
        var trace = session.Trace = new GpuResourceTrace();
        Assert.Equal(info.BytesSize, trace.Snapshot().CachedBytes);
        using (var frame = session.Submit(info, canvas => canvas.Clear(SKColors.Blue)))
        {
            await frame.Ready;
            Assert.False(frame.UsesCompletionSignal);
            var snapshot = trace.Snapshot();
            Assert.Equal(info.BytesSize, snapshot.BudgetBytes);
            Assert.Equal(info.BytesSize, snapshot.ActiveBytes);
            Assert.Equal(0, snapshot.CachedBytes);
            Assert.Equal(1, snapshot.SyncSubmissions);
            Assert.Equal(0, snapshot.AsyncSubmissions);
            Assert.Equal(1, snapshot.Reuses);
            Assert.Equal(snapshot.Rents, frame.TraceId);
            Assert.Equal(0, snapshot.Returns);
        }
        Assert.Equal(info.BytesSize, trace.Snapshot().CachedBytes);
        Assert.Equal(1, trace.Snapshot().Returns);
        session.Dispose();
        Assert.Equal(0, trace.Snapshot().ActiveBytes);
        Assert.Equal(0, trace.Snapshot().CachedBytes);
    }

    [GpuTextureFact]
    public void LargeReturnEvictsOnlyTheOldestTexturesNeededForTheBudget()
    {
        var small = new SKImageInfo(16, 16, SKColorType.Bgra8888, SKAlphaType.Premul);
        var large = new SKImageInfo(48, 16, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(4 * small.BytesSize, out var reason);
        Assert.True(session is not null, reason);
        var trace = session.Trace = new GpuResourceTrace();
        nint latest;
        nint surface;
        using (var big = session.Render(large, canvas => canvas.Clear(SKColors.Blue)))
        {
            surface = big.Texture;
            using var fourth = session.Render(small, canvas => canvas.Clear(SKColors.Green));
            using var third = session.Render(small, canvas => canvas.Clear(SKColors.Red));
            using var second = session.Render(small, canvas => canvas.Clear(SKColors.Black));
            using var first = session.Render(small, canvas => canvas.Clear(SKColors.White));
            // Using declarations return the four small textures in reverse order.
            latest = fourth.Texture;
        }
        Assert.Equal(4 * small.BytesSize, trace.Snapshot().CachedBytes);
        using var reusedSmall = session.Render(small, canvas => canvas.Clear(SKColors.Blue));
        using var reusedLarge = session.Render(large, canvas => canvas.Clear(SKColors.Red));
        Assert.Equal(latest, reusedSmall.Texture);
        Assert.Equal(surface, reusedLarge.Texture);
        Assert.Equal(2, trace.Snapshot().Reuses);
        Assert.Equal(0, trace.Snapshot().CachedBytes);
    }

    [GpuTextureFact]
    public async Task FailedSignalReturnsToOriginalTraceAfterDetaching()
    {
        var info = new SKImageInfo(32, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(4 * info.BytesSize, out var reason);
        Assert.True(session is not null, reason);
        var trace = session.Trace = new GpuResourceTrace();
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var frame = session.Render(info, canvas => canvas.Clear(SKColors.Blue));
        frame.Track(signal.Task);
        frame.Dispose();
        session.Trace = null;
        var pending = trace.Snapshot();
        Assert.Equal(1, pending.AsyncSubmissions);
        Assert.Equal(1, pending.PendingSignals);
        Assert.Equal(0, pending.Returns);
        signal.SetException(new IOException("Device loss"));
        await Assert.ThrowsAsync<IOException>(() => frame.Ready);
        var completed = trace.Snapshot();
        Assert.Equal(0, completed.PendingSignals);
        Assert.Equal(1, completed.PeakSignals);
        Assert.Equal(1, completed.Returns);
        Assert.Equal(0, completed.ActiveBytes);
        Assert.Equal(0, completed.CachedBytes);
        Assert.Contains(trace.RecentEvents(), e => e.TraceId == frame.TraceId && e.Kind == "return");
    }

    [GpuTextureFact]
    public void ClosingDrainsLastBatchOfRetiredPictures()
    {
        using var session = GpuRenderSession.TryCreate(65536, out var reason);
        Assert.True(session is not null, reason);
        var trace = session.Trace = new GpuResourceTrace();
        for (var i = 0; i < 3; i++)
        {
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(SKRect.Create(32, 8)).Clear(SKColors.Red);
            session.Retire(recorder.EndRecording());
        }
        Assert.Equal(0, trace.Snapshot().DrainBatches);
        session.Dispose();
        var snapshot = trace.Snapshot();
        Assert.Equal(1, snapshot.DrainBatches);
        Assert.Equal(3, snapshot.DrainedPictures);
        Assert.Equal(3, snapshot.MaxDrainBatch);
    }

    [MetalFact]
    public async Task WindowAndMirrorKeepIndependentLeasesUntilSkiaReleasesBoth()
    {
        var info = new SKImageInfo(32, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(4 * info.BytesSize, out var reason);
        Assert.True(session is not null, reason);
        var trace = session.Trace = new GpuResourceTrace();
        var frame = session.Submit(info, canvas => canvas.Clear(SKColors.Blue));
        await frame.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        MetalTestContext.Run((context, _) =>
        {
            using var main = frame.Borrow(context, session.Device);
            using var mirror = frame.Borrow(context, session.Device);
            frame.Dispose();
            Assert.NotNull(main);
            Assert.NotNull(mirror);
            Assert.Equal(2, trace.Snapshot().WindowBorrows);
            main.Dispose();
            Assert.Equal(0, trace.Snapshot().Returns);
        });
        var snapshot = trace.Snapshot();
        Assert.Equal(2, snapshot.WindowReleases);
        Assert.Equal(1, snapshot.Returns);
        Assert.Equal(0, snapshot.ActiveBytes);
        Assert.Equal(0, snapshot.PendingSignals);
        Assert.Equal(frame.UsesCompletionSignal ? 1 : 0, snapshot.AsyncSubmissions);
        Assert.Equal(frame.UsesCompletionSignal ? 0 : 1, snapshot.SyncSubmissions);
    }
}
