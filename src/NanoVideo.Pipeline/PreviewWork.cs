using SkiaSharp;

namespace NanoVideo.Pipeline;

// Precomputes only independent media materials without feedback. The final composite still draws layers in their original order.
internal sealed class PreviewWork(SKSizeI size, CancellationToken token) : IAsyncDisposable
{
    private readonly List<Task<SKPicture>> pending = [];

    internal (NanoVideo.Media.VideoSource Source, double Seconds, nint Device,
        Task<NanoVideo.Media.VideoFrameStorage?> Ready)? PendingVideo { get; set; }
    // Retain up to two additional canvas results per frame to avoid allocating a full-sized buffer concurrently for every asset.
    internal bool Available => pending.Count < 2 && NanoVideo.Rendering.GpuRenderSession.Current is null;

    internal Action<SKCanvas> Record(Action<SKCanvas> render)
    {
        var task = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var recorder = new SKPictureRecorder();
            render(recorder.BeginRecording(SKRect.Create(size.Width, size.Height)));
            return recorder.EndRecording();
        }, token);
        pending.Add(task);
        return canvas => canvas.DrawPicture(task.GetAwaiter().GetResult());
    }

    public async ValueTask DisposeAsync()
    {
        // A frame can be canceled before waiting and transparent layers may go unused. Propagate failures only to callers that draw the result.
        if (PendingVideo is { } video)
        {
            await ((Task)video.Ready).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (video.Ready.IsCompletedSuccessfully)
            {
                video.Ready.Result?.Release();
            }
        }
        foreach (var task in pending)
        {
            await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (task.IsCompletedSuccessfully)
            {
                task.Result.Dispose();
            }
        }
    }
}
