using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class GpuRenderSessionTests
{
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
