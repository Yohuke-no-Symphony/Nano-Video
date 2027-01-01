using NanoVideo.Core.Frames;

namespace NanoVideo.Export.Tests;

public sealed class OrderedFramesTests
{
    [Fact]
    public async Task OnlyFinishedRecordingsOverlapAndBuffersReturnInSourceOrder()
    {
        var plan = ExportBufferPlan.ForWorker(32, false, 2048, 8, allowRecording: true);
        Assert.Equal(1, plan.Parallelism);
        Assert.Equal(4, plan.RasterParallelism);
        var buffers = plan.Allocate(32);
        var completed = new List<MemoryStream>();
        using var secondDrawn = new ManualResetEventSlim();
        async Task<MemoryStream> Record(FrameContext frame, CancellationToken token)
        {
            Assert.Equal(frame.FrameIndex, completed.Count);
            await Task.Yield();
            var picture = new MemoryStream([(byte)frame.FrameIndex]);
            completed.Add(picture);
            return picture;
        }

        ReadOnlyMemory<byte> Draw(FrameContext frame, MemoryStream picture)
        {
            if (frame.FrameIndex == 0)
            {
                Assert.True(secondDrawn.Wait(TimeSpan.FromSeconds(10)));
            }
            else if (frame.FrameIndex == 1)
            {
                secondDrawn.Set();
            }
            var buffer = buffers[frame.FrameIndex % buffers.Length];
            buffer[0] = (byte)picture.ReadByte();
            return buffer;
        }

        var render = OrderedFrames.FromRecordings<MemoryStream>(Record, Draw);
        var index = 0;
        await foreach (var frame in OrderedFrames.Render(new(60), 24, plan, render, default))
        {
            await Task.Yield();
            Assert.Equal((byte)index++, frame.Span[0]);
        }
        Assert.Equal(24, index);
        Assert.All(completed, picture => Assert.False(picture.CanRead));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedRecordOrDrawDrainsAndDisposesEveryRecording(bool failRecording)
    {
        var pictures = new List<MemoryStream>();
        var failure = new InvalidOperationException();
        Task<MemoryStream> Record(FrameContext frame, CancellationToken token)
        {
            if (failRecording && frame.FrameIndex == 1)
            {
                throw failure;
            }
            var picture = new MemoryStream();
            pictures.Add(picture);
            return Task.FromResult(picture);
        }
        var render = OrderedFrames.FromRecordings<MemoryStream>(Record, (frame, _) =>
            !failRecording && frame.FrameIndex == 1 ? throw failure : new byte[4]);
        var plan = new ExportBufferPlan(1, Overlap: true, RasterParallelism: 3);
        var sequence = OrderedFrames.Render(new(60), 90, plan, render, default);
        await using var frames = sequence.GetAsyncEnumerator();
        Assert.True(await frames.MoveNextAsync());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => frames.MoveNextAsync().AsTask());
        Assert.Same(failure, error);
        Assert.All(pictures, picture => Assert.False(picture.CanRead));
        if (failRecording)
        {
            Assert.Single(pictures);
        }
    }

    [Fact]
    public async Task StatefulProducerCanPrepareOneFrameWhileThePreviousBufferIsBeingWritten()
    {
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var steps = 0;
        var buffers = new[] { new byte[1], new byte[1] };
        Task<ReadOnlyMemory<byte>> Render(FrameContext frame, CancellationToken token)
        {
            var index = Interlocked.Increment(ref steps) - 1;
            Assert.Equal((long)index, frame.FrameIndex);
            var buffer = buffers[index % 2];
            buffer[0] = (byte)index;
            if (index == 1)
            {
                second.SetResult();
            }
            return Task.FromResult<ReadOnlyMemory<byte>>(buffer);
        }

        await using var frames = OrderedFrames.Render(new(24), 6, new(1, Overlap: true), Render, default).GetAsyncEnumerator();
        Assert.True(await frames.MoveNextAsync());
        await second.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, Volatile.Read(ref steps));
        Assert.Equal(0, frames.Current.Span[0]);
        for (byte index = 1; index < 6; index++)
        {
            Assert.True(await frames.MoveNextAsync());
            Assert.Equal(index, frames.Current.Span[0]);
        }
        Assert.False(await frames.MoveNextAsync());
    }

    [Fact]
    public async Task OverlapDoesNotStartTheNextSimulationBeforeThePreviousStepFinishes()
    {
        var active = 0;
        async Task<ReadOnlyMemory<byte>> Render(FrameContext frame, CancellationToken token)
        {
            Assert.Equal(1, Interlocked.Increment(ref active));
            await Task.Yield();
            Assert.Equal(0, Interlocked.Decrement(ref active));
            return new[] { (byte)frame.FrameIndex };
        }

        var index = 0;
        await foreach (var bytes in OrderedFrames.Render(new(24), 20, new(1, Overlap: true), Render, default))
        {
            Assert.Equal((byte)index++, bytes.Span[0]);
        }
        Assert.Equal(20, index);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationOrEarlyConsumerExitDrainsTheInFlightFrame(bool cancel)
    {
        using var stop = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanedUp = false;
        async Task<ReadOnlyMemory<byte>> Render(FrameContext frame, CancellationToken token)
        {
            if (frame.FrameIndex == 0)
            {
                return new byte[4];
            }
            try
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return ReadOnlyMemory<byte>.Empty;
            }
            finally
            {
                cleanedUp = true;
            }
        }

        var sequence = OrderedFrames.Render(new(24), 5, new(1, Overlap: true), Render, stop.Token);
        await using (var frames = sequence.GetAsyncEnumerator())
        {
            Assert.True(await frames.MoveNextAsync());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (cancel)
            {
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => frames.MoveNextAsync().AsTask());
            }
        }
        Assert.True(cleanedUp);
    }

    [Fact]
    public void BudgetIncludesPaddingAndNeverForcesOverlappingSimulation()
    {
        const int SIZE = 3840 * 2160 * 4;
        var plan = ExportBufferPlan.ForWorker(SIZE, false, 2 * SIZE, 12);
        Assert.Equal(1, plan.Parallelism);
        Assert.Equal(1, plan.BufferCount);
        plan = ExportBufferPlan.ForWorker(SIZE, false, 2 * (SIZE + 16), 12);
        Assert.Equal(1, plan.Parallelism);
        Assert.Equal(2, plan.BufferCount);
        Assert.Equal(16, plan.PaddingBytes);
        plan = ExportBufferPlan.ForWorker(SIZE, true, 2 * (SIZE + 16), 12);
        Assert.Equal(2, plan.Parallelism);
        Assert.Equal(2, plan.BufferCount);
        Assert.Equal(0, ExportBufferPlan.ForWorker(Array.MaxLength - 1, false, 0, 1).PaddingBytes);
        Assert.Equal(1, ExportBufferPlan.ForWorker(SIZE, false, 3 * SIZE, 12, allowRecording: true).RasterParallelism);
        Assert.Equal(1, ExportBufferPlan.ForWorker(SIZE, false, 32 * SIZE, 2, allowRecording: true).RasterParallelism);
        Assert.Equal(1, ExportBufferPlan.ForWorker(SIZE, false, 32 * SIZE, 12, allowOverlap: false, allowRecording: true).BufferCount);
        Assert.Equal(1, ExportBufferPlan.ForWorker(SIZE, true, 32 * SIZE, 12, allowRecording: true).RasterParallelism);
    }
}
