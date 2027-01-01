using NanoVideo.Desktop.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackSubmissionTests
{
    [Fact]
    public void AStallKeepsThePendingFrameWhenItsDeadlineCanStillBeMet()
    {
        var scheduler = new PreviewScheduler();
        var cadence = PreviewCadence.Create(new(60), 0, 0, 2);
        scheduler.Configure(cadence, true);
        PreviewSlot Next(double position) =>
            scheduler.Select(position, PreviewQuality.Full, false, false, 0, out _)!.Value.Slot;
        var first = Next(0);
        Assert.Null(scheduler.RecoveryDelay(first, .006, .006));
        var second = Next(.006);
        var third = Next(.034);
        scheduler.Pending = default(PreviewRequest) with { Slot = third };
        // The second evaluation stalled. At the recent steady cost, the third frame can
        // still arrive at 42 ms, inside its interval from 33.3 to 50 ms.
        Assert.Null(scheduler.RecoveryDelay(second, .036, .030));
        Assert.Equal(third, scheduler.Pending?.Slot);
        scheduler.Pending = null;
        var fourth = Next(.050);
        scheduler.Pending = default(PreviewRequest) with { Slot = fourth };
        Assert.Equal(.030, scheduler.RecoveryDelay(third, .066, .030));
        Assert.Null(scheduler.Pending);
        Assert.Equal(5, scheduler.Select(.066, PreviewQuality.Full, false, false, .030, out _)!.Value.Slot.Index);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ProducerRunsAheadOnlyToItsBudgetAndPublishesInFrameOrder(int capacity)
    {
        var submissions = new PlaybackSubmissions(capacity);
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var visible = new List<int>();
        Task space = Task.CompletedTask;
        for (var index = 0; index < capacity; ++index)
        {
            var frame = index;
            var signal = index == 0 ? first.Task : Task.CompletedTask;
            Assert.True(space.IsCompletedSuccessfully);
            space = submissions.Schedule(signal, error =>
            {
                Assert.Null(error);
                visible.Add(frame);
            });
        }
        Assert.Empty(visible);
        Assert.Equal(capacity, submissions.InFlight);
        Assert.False(space.IsCompleted);
        Assert.False(submissions.Completion.IsCompleted);
        first.SetResult();
        await space.WaitAsync(TestContext.Current.CancellationToken);
        await submissions.Completion.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(Enumerable.Range(0, capacity), visible);
        Assert.Equal(0, submissions.InFlight);
    }

    [Fact]
    public async Task FailedPublicationDoesNotStrandOrReleaseTheNextTextureEarly()
    {
        var submissions = new PlaybackSubmissions(2);
        var fault = new InvalidOperationException("Window closed");
        await submissions.Schedule(Task.CompletedTask, _ => throw fault);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = false;
        var first = submissions.Schedule(second.Task, failure =>
        {
            Assert.Same(fault, failure);
            released = true;
        });
        Assert.Same(fault, await Assert.ThrowsAsync<InvalidOperationException>(() => first));
        Assert.False(released);
        second.SetResult();
        await submissions.Completion.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(released);
    }

    [Fact]
    public async Task CompletionReleasesAnExpiredFrameAndReportsFailedFramesBeforeContinuing()
    {
        var submissions = new PlaybackSubmissions(2);
        var old = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var generation = 1;
        var released = 0;
        var failures = new List<Exception>();
        await submissions.Schedule(old.Task, error =>
        {
            Assert.Null(error);
            if (generation != 1)
            {
                released++;
            }
        });
        generation++;
        var fault = new InvalidOperationException("Device lost");
        var next = submissions.Schedule(Task.FromException(fault), error => failures.Add(error!));
        Assert.Equal(0, released);
        Assert.Empty(failures);
        old.SetResult();
        await next.WaitAsync(TestContext.Current.CancellationToken);
        await submissions.Schedule(Task.FromCanceled(new(true)), error => failures.Add(error!));
        await submissions.Completion.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, released);
        Assert.Same(fault, failures[0]);
        Assert.IsAssignableFrom<OperationCanceledException>(failures[1]);
        var shown = 0;
        await submissions.Schedule(Task.CompletedTask, error =>
        {
            Assert.Null(error);
            ++shown;
        });
        Assert.Equal(1, shown);
    }
}
