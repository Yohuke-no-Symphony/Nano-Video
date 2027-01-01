using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class GpuRenderSessionTests
{
    [GpuTextureFact]
    public async Task QueuedLayerPreservesIsolationAndPixelsAcrossDelayedPlayback()
    {
        var info = new SKImageInfo(3840, 2160, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(4 * info.BytesSize, out var reason);
        Assert.True(session is not null, reason);
        static void Layer(SKCanvas canvas)
        {
            canvas.Clear(SKColors.Transparent);
            using var brush = new SKPaint { Color = SKColors.Cyan.WithAlpha(127), IsAntialias = true };
            canvas.DrawCircle(42.6f, 28, 19.3f, brush);
            brush.Color = SKColors.Red.WithAlpha(203);
            canvas.DrawRect(17, 0, 52, 65, brush);
            brush.BlendMode = SKBlendMode.Clear;
            canvas.DrawRect(30, 15, 20, 20, brush);
            // A flipped 4K render target loses subpixel precision near the top edge.
            brush.BlendMode = SKBlendMode.SrcOver;
            brush.StrokeWidth = 1.3f;
            for (var i = 0; i < 64; i++)
            {
                var y = i * 31.671f;
                canvas.DrawLine(2.37f, y + .089f, 3800.61f, y + 43.617f, brush);
            }
        }

        using var baseline = session.RenderImage(info, Layer);
        using var expected = session.Render(info, canvas =>
        {
            canvas.Clear(SKColors.Blue);
            canvas.DrawImage(baseline, 0, 0);
        });
        using var recorder = new SKPictureRecorder();
        var target = recorder.BeginRecording(SKRect.Create(info.Width, info.Height));
        target.Clear(SKColors.Blue);
        session.RecordLayer(target, info, Layer);
        using var recorded = recorder.EndRecording();
        using var frame = session.Submit(info, canvas => canvas.DrawPicture(recorded));
        await frame.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        using var actualImage = frame.Readback();
        using var expectedImage = expected.Readback();
        using var actualPixels = SKBitmap.FromImage(actualImage);
        using var expectedPixels = SKBitmap.FromImage(expectedImage);
        Assert.True(expectedPixels.GetPixelSpan().SequenceEqual(actualPixels.GetPixelSpan()));
    }

    [GpuTextureFact]
    public async Task PendingWriteAndLastConsumerBothProtectPooledStorage()
    {
        var info = new SKImageInfo(16, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = session.Render(info, canvas => canvas.Clear(SKColors.Blue));
        first.Track(signal.Task);
        first.Dispose();
        try
        {
            using var second = session.Submit(info, canvas => canvas.Clear(SKColors.Red));
            Assert.Equal(GpuRenderSession.MaxPendingFrames > 1, second.UsesCompletionSignal);
            Assert.False(first.Ready.IsCompleted);
            Assert.NotEqual(first.Texture, second.Texture);
            await second.Ready.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(second.ReadyAt > 0);
            using var reader = second.Retain();
            signal.SetResult();
            await first.Ready.WaitAsync(TimeSpan.FromSeconds(10));
            using var third = session.Submit(info, canvas => canvas.Clear(SKColors.Green));
            Assert.Equal(first.Texture, third.Texture);
            await third.Ready;
            using var image = reader.Readback();
            using var bitmap = SKBitmap.FromImage(image);
            Assert.Equal(SKColors.Red, bitmap.GetPixel(0, 0));
        }
        finally
        {
            signal.TrySetResult();
        }
    }

    [GpuTextureFact]
    public async Task CanceledConsumerCannotDestroyProducerBeforeFailureIsObserved()
    {
        var info = new SKImageInfo(16, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var frame = session.Render(info, canvas => canvas.Clear(SKColors.Red));
        frame.Track(signal.Task);
        session.Dispose();
        frame.Dispose();
        signal.SetException(new InvalidOperationException("Device lost"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => frame.Ready);
        Assert.Throws<ObjectDisposedException>(() => frame.Retain());
    }

    [GpuTextureFact]
    public async Task WindowRetiresPicturesWithoutMutatingTheActiveProducerContext()
    {
        var info = new SKImageInfo(16, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        using var recorder = new SKPictureRecorder();
        using (var image = session.RenderImage(info, canvas => canvas.Clear(SKColors.Blue)))
        {
            recorder.BeginRecording(SKRect.Create(16, 8)).DrawImage(image, 0, 0);
        }
        var picture = recorder.EndRecording();
        var frame = session.Render(info, canvas => canvas.DrawPicture(picture));
        frame.KeepSessionAlive();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        var producer = Task.Run(() =>
        {
            using var next = session.Render(info, canvas =>
            {
                started.SetResult();
                Assert.True(resume.Wait(TimeSpan.FromSeconds(10)));
                canvas.Clear(SKColors.Green);
            });
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            frame.ReleaseFrame(picture);
            Assert.NotEqual(0, picture.Handle);
        }
        finally
        {
            resume.Set();
            await producer;
        }
        session.Dispose();
        Assert.Equal(0, picture.Handle);
    }

    [GpuTextureFact]
    public async Task PublishedTextureSurvivesProducerShutdownAndReturnsOnlyAfterLastReader()
    {
        var info = new SKImageInfo(16, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        var previous = GpuRenderSession.Current;
        GpuTexture reader;
        using (session.Activate())
        {
            await Task.Yield();
            Assert.Same(session, GpuRenderSession.Current);
            using var frame = session.Render(info, canvas => canvas.Clear(SKColors.Red));
            frame.KeepSessionAlive();
            reader = frame.Retain();
        }
        Assert.Same(previous, GpuRenderSession.Current);
        using (reader)
        {
            using (var next = session.Render(info, canvas => canvas.Clear(SKColors.Green)))
            {
                Assert.NotEqual(reader.Texture, next.Texture);
            }
            session.Dispose();
            Assert.Throws<ObjectDisposedException>(() => session.Acquire());
            using var image = reader.Readback();
            using var bitmap = SKBitmap.FromImage(image);
            Assert.Equal(SKColors.Red, bitmap.GetPixel(0, 0));
        }
        Assert.Throws<ObjectDisposedException>(() => reader.Retain());
        Assert.Throws<ObjectDisposedException>(() => session.Render(info, static _ => { }));
    }
}
