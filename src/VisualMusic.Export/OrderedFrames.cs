using System.Runtime.CompilerServices;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;

namespace VisualMusic.Export;

internal static class OrderedFrames
{
    internal static async IAsyncEnumerable<ReadOnlyMemory<byte>> Render(FrameRate rate, long count, int parallelism,
        Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (parallelism == 1)
        {
            for (var i = 0L; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                yield return await render(new(i, rate), token).ConfigureAwait(false);
            }
            yield break;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var queue = new Queue<Task<ReadOnlyMemory<byte>>>();
        try
        {
            for (var i = 0L; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                // 迭代器恢复时上一帧已经写完，此时才可以复用对应位置的像素缓冲。
                if (queue.Count == parallelism)
                {
                    yield return await queue.Dequeue().ConfigureAwait(false);
                }
                var frame = new FrameContext(i, rate);
                queue.Enqueue(Task.Run(() => render(frame, stop.Token), stop.Token));
            }
            while (queue.TryDequeue(out var pending))
            {
                yield return await pending.ConfigureAwait(false);
            }
        }
        finally
        {
            stop.Cancel();
            // 确保在释放曲绘和音轨之前结束在途任务，保留首个失败原因。
            await ((Task)Task.WhenAll(queue)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
