using System.Runtime.CompilerServices;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export;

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
                // When the iterator resumes, the last frame has finished writing and its pixel buffer is safe to reuse.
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
            // Finish pending work before releasing artwork and audio tracks. Preserve the first failure.
            await ((Task)Task.WhenAll(queue)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
