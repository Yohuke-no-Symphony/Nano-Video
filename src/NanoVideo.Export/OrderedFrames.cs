using System.Runtime.CompilerServices;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export;

internal static class OrderedFrames
{
    // The producer invokes this delegate in frame order. Only immutable, finished recordings
    // can outlive a simulation step. Each raster task owns its recording through cancellation.
    internal static Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> FromRecordings<T>(
        Func<FrameContext, CancellationToken, Task<T>> record,
        Func<FrameContext, T, ReadOnlyMemory<byte>> rasterize) where T : IDisposable
    {
        Task tail = Task.CompletedTask;
        return async (frame, token) =>
        {
            var previous = tail;
            var recording = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return await record(frame, token).ConfigureAwait(false);
            }, token);
            tail = recording;
            using var picture = await recording.ConfigureAwait(false);
            // Let the next recorder run even when this continuation runs inline on its thread.
            return await Task.Run(() => rasterize(frame, picture), token).ConfigureAwait(false);
        };
    }

    internal static async IAsyncEnumerable<ReadOnlyMemory<byte>> Render(FrameRate rate, long count, ExportBufferPlan plan,
        Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (plan.BufferCount == 1)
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
                ReadOnlyMemory<byte>? ready = null;
                if (queue.Count == plan.InFlight)
                {
                    // Only a spare buffer lets us submit another frame before the synchronous write returns.
                    var pixels = await queue.Dequeue().ConfigureAwait(false);
                    if (plan.Overlap)
                    {
                        ready = pixels;
                    }
                    else
                    {
                        yield return pixels;
                    }
                    token.ThrowIfCancellationRequested();
                }
                var frame = new FrameContext(i, rate);
                queue.Enqueue(plan.RasterParallelism > 1
                    ? render(frame, stop.Token)
                    : Task.Run(() => render(frame, stop.Token), stop.Token));
                if (ready.HasValue)
                {
                    yield return ready.Value;
                }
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
