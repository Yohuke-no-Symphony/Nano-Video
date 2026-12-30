using SkiaSharp;

namespace NanoVideo.Pipeline;

// 仅提前计算独立、无反馈的素材材质。最终合成依然按原始图层顺序绘制。
internal sealed class PreviewWork(SKSizeI size, CancellationToken token) : IAsyncDisposable
{
    private readonly List<Task<SKPicture>> pending = [];

    // 每帧最多额外保留两个画布的结果，避免随素材数量并发分配全尺寸缓冲。
    internal bool Available => pending.Count < 2;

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
        // 画面可能在等待前就被取消，透明层也可能根本不会被取用。仅由实际绘制的调用方传播失败。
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
