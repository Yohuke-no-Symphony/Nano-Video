using NanoVideo.Application.Tasks;

namespace NanoVideo.Application.Tests;

public sealed class StudioTaskServiceTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(null, 2d, null)]
    [InlineData(1d, null, null)]
    [InlineData(1d, 0d, null)]
    [InlineData(1d, -1d, null)]
    [InlineData(double.NaN, 1d, null)]
    [InlineData(1d, double.PositiveInfinity, null)]
    [InlineData(-1d, 10d, 0d)]
    [InlineData(98d, 100d, .98)]
    [InlineData(101d, 100d, 1d)]
    public void OnlyMeasuredProgressHasAFraction(double? completed, double? total, double? expected)
    {
        Assert.Equal(expected, new StudioTaskProgress("Spectrum", completed, total).Fraction);
    }

    [Fact]
    public async Task SubmissionStartsOnCallerAndPublishesStableSnapshots()
    {
        IStudioTaskService service = new StudioTaskService();
        var caller = SynchronizationContext.Current;
        var updates = new List<StudioTaskSnapshot>();
        service.Changed += (_, _) => throw new InvalidOperationException();
        service.Changed += (_, _) => updates.Add(service.GetSnapshots().Single());
        var release = Gate();
        StudioTaskContext? operation = null;
        var handle = service.Submit(new StudioTask<int>("Preview", async context =>
        {
            operation = context;
            Assert.Same(caller, SynchronizationContext.Current);
            context.ReportProgress(new("Spectrum", 98, 100, "stream"));
            await release.Task;
            return 42;
        }, "Timeline"));

        Assert.NotNull(operation);
        Assert.Equal(2, updates.Count);
        Assert.Null(updates[0].Progress.Stage);
        Assert.Equal(handle.Snapshot, updates[1]);
        Assert.Equal("Timeline", handle.Snapshot.ScopeDisplayName);
        Assert.Equal(.98, handle.Snapshot.Progress.Fraction);
        using var wait = new CancellationTokenSource();
        wait.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handle.WaitAsync(wait.Token));
        Assert.False(operation.CancellationToken.IsCancellationRequested);
        release.SetResult();
        Assert.Equal(42, await handle.WaitAsync().WaitAsync(timeout));
        Assert.Same(handle.Completion, ((StudioTaskHandle)handle).Completion);
        operation.ReportProgress(new("Late"));
        Assert.Equal("Spectrum", handle.Snapshot.Progress.Stage);
        Assert.Equal(StudioTaskState.Succeeded, handle.Snapshot.State);
        Assert.Equal(handle.Snapshot, Assert.Single(service.GetSnapshots()));
        Assert.False(handle.RequestCancel());
    }

    [Fact]
    public async Task CancellationPreventsCommitAndDrainWaitsForCleanup()
    {
        var service = new StudioTaskService();
        var release = Gate();
        var cleanup = Gate();
        var handle = service.Submit(new StudioTask("Export", async context =>
        {
            try
            {
                await release.Task;
                context.EnterCommit();
            }
            finally
            {
                await cleanup.Task;
            }
        }));
        Assert.True(service.RequestCancel(handle.Id));
        Assert.False(handle.RequestCancel());
        Assert.Equal(StudioTaskState.Cancelling, handle.Snapshot.State);
        Assert.False(handle.Snapshot.CanCancel);
        release.SetResult();
        var drain = service.DrainAsync();
        Assert.False(drain.IsCompleted);
        Assert.False(handle.Completion.IsCompleted);
        cleanup.SetResult();
        await drain.WaitAsync(timeout);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handle.WaitAsync());
        Assert.Equal(StudioTaskState.Cancelled, handle.Snapshot.State);
        Assert.Null(handle.Snapshot.ErrorSummary);
    }

    [Fact]
    public async Task CleanupFailuresFromCancellationCallbacksReachTheHandle()
    {
        var service = new StudioTaskService();
        var release = Gate();
        var failure = new IOException("Cleanup failed");
        var handle = service.Submit(new StudioTask("Export", context =>
        {
            context.CancellationToken.Register(() =>
            {
                release.SetResult();
                throw failure;
            });
            return release.Task;
        }));
        Assert.True(handle.RequestCancel());
        var error = await Assert.ThrowsAsync<AggregateException>(() => handle.Completion.WaitAsync(timeout));
        Assert.Same(failure, Assert.Single(error.InnerExceptions));
        Assert.Equal(StudioTaskState.Failed, Assert.Single(service.GetSnapshots()).State);
    }

    [Fact]
    public async Task ConcurrentCancelAndCommitHaveExactlyOneWinner()
    {
        var service = new StudioTaskService();
        var start = Gate();
        var handles = Enumerable.Range(0, 32).Select(_ => service.Submit(new StudioTask("Export", async context =>
        {
            await start.Task.ConfigureAwait(false);
            context.EnterCommit();
        }))).ToArray();
        var attempts = handles.Select(async handle =>
        {
            await start.Task.ConfigureAwait(false);
            return handle.RequestCancel();
        }).ToArray();
        start.SetResult();
        var cancelled = await Task.WhenAll(attempts).WaitAsync(timeout);
        await service.DrainAsync().WaitAsync(timeout);
        for (var i = 0; i < handles.Length; i++)
        {
            Assert.Equal(cancelled[i] ? StudioTaskState.Cancelled : StudioTaskState.Succeeded, handles[i].Snapshot.State);
        }
        Assert.Equal(handles.Length, service.GetSnapshots().Select(item => item.Id).Distinct().Count());
    }

    [Fact]
    public async Task CommitRejectsCancellationAndFailureIsVisibleEvenForTransientOperations()
    {
        var service = new StudioTaskService();
        var release = Gate();
        var failure = new IOException("Destination changed");
        var handle = service.Submit(new StudioTask("Save", async context =>
        {
            context.EnterCommit();
            await release.Task;
            throw failure;
        }, keepHistory: false));
        Assert.Equal(StudioTaskState.Committing, handle.Snapshot.State);
        Assert.False(handle.RequestCancel());
        var drain = service.DrainAsync();
        release.SetResult();
        await drain.WaitAsync(timeout);
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => handle.Completion));
        var snapshot = Assert.Single(service.GetSnapshots());
        Assert.Equal(StudioTaskState.Failed, snapshot.State);
        Assert.Equal(failure.Message, snapshot.ErrorSummary);
    }

    [Fact]
    public async Task LateCancellationDoesNotDiscardResultsAndTransientReloadsSkipHistory()
    {
        var service = new StudioTaskService();
        var release = Gate();
        var success = service.Submit(new StudioTask<int>("Preview", async _ =>
        {
            await release.Task;
            return 1;
        }, keepHistory: false));
        var cancelled = service.Submit(new StudioTask("Preview", async context =>
        {
            await release.Task;
            context.CancellationToken.ThrowIfCancellationRequested();
        }, keepHistory: false));
        Assert.True(success.RequestCancel());
        Assert.True(cancelled.RequestCancel());
        release.SetResult();
        Assert.Equal(1, await success.Completion.WaitAsync(timeout));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Completion.WaitAsync(timeout));
        Assert.Equal(StudioTaskState.Succeeded, success.Snapshot.State);
        Assert.Equal(StudioTaskState.Cancelled, cancelled.Snapshot.State);
        Assert.Empty(service.GetSnapshots());
    }

    [Fact]
    public async Task OnlyRecentHistoryIsRetainedAndClearingKeepsActiveTasks()
    {
        var service = new StudioTaskService();
        var release = Gate();
        var pending = service.Submit(new StudioTask("Open", _ => release.Task, canCancel: false));
        Assert.False(pending.RequestCancel());
        var completed = Enumerable.Range(0, 51)
            .Select(_ => service.Submit(new StudioTask("Save", _ => Task.CompletedTask))).ToArray();
        var snapshots = service.GetSnapshots();
        Assert.Equal(pending.Id, snapshots[0].Id);
        Assert.Equal(completed.Skip(1).Reverse().Select(item => item.Id), snapshots.Skip(1).Select(item => item.Id));
        service.ClearHistory();
        Assert.Equal(pending.Snapshot, Assert.Single(service.GetSnapshots()));
        release.SetResult();
        await pending.Completion.WaitAsync(timeout);
        Assert.True(Assert.Single(service.GetSnapshots()).IsFinished);
    }

    [Fact]
    public async Task ChangingConcurrencyOnlyAffectsPendingWork()
    {
        IStudioTaskService service = new StudioTaskService();
        Assert.Equal(4, service.MaximumConcurrentTasks);
        Assert.Throws<ArgumentOutOfRangeException>(() => service.MaximumConcurrentTasks = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => service.MaximumConcurrentTasks = 33);
        service.MaximumConcurrentTasks = 1;
        var release = Gate();
        var secondStarted = Gate();
        var releaseSecond = Gate();
        var first = service.Submit(new StudioTask("Load", _ => release.Task));
        var second = service.Submit(new StudioTask("Render", _ =>
        {
            secondStarted.SetResult();
            return releaseSecond.Task;
        }));
        Assert.Equal(StudioTaskState.Queued, second.Snapshot.State);
        service.MaximumConcurrentTasks = 2;
        await secondStarted.Task.WaitAsync(timeout);
        service.MaximumConcurrentTasks = 1;
        var third = service.Submit(new StudioTask<int>("Read", _ => Task.FromResult(42)));
        release.SetResult();
        await first.Completion.WaitAsync(timeout);
        Assert.Equal(StudioTaskState.Running, second.Snapshot.State);
        Assert.Equal(StudioTaskState.Queued, third.Snapshot.State);
        releaseSecond.SetResult();
        Assert.Equal(42, await third.Completion.WaitAsync(timeout));
    }

    [Fact]
    public async Task OlderResourceRequestsKeepTheirPlaceWhileIndependentTasksCanRun()
    {
        var service = new StudioTaskService();
        var release = Gate();
        var resources = new[] { "source" };
        var first = service.Submit(new StudioTask("Open", _ => release.Task) { Resources = resources });
        resources[0] = "changed";
        var releaseCopy = Gate();
        var second = service.Submit(new StudioTask("Copy", _ => releaseCopy.Task) { Resources = ["source", "output"] });
        var third = service.Submit(new StudioTask("Save", _ => Task.CompletedTask) { Resources = ["output"] });
        var independent = service.Submit(new StudioTask("Preview", _ => Task.CompletedTask) { Resources = ["other"] });
        Assert.Equal(StudioTaskState.Succeeded, independent.Snapshot.State);
        Assert.Equal(StudioTaskState.Queued, second.Snapshot.State);
        Assert.Equal(StudioTaskState.Queued, third.Snapshot.State);
        release.SetResult();
        await first.Completion.WaitAsync(timeout);
        Assert.Equal(StudioTaskState.Running, second.Snapshot.State);
        Assert.Equal(StudioTaskState.Queued, third.Snapshot.State);
        releaseCopy.SetResult();
        await third.Completion.WaitAsync(timeout);
        Assert.Equal(StudioTaskState.Succeeded, second.Snapshot.State);
    }

    [Fact]
    public async Task CancellingQueuedTaskReleasesItsReservationsWithoutRunningIt()
    {
        var service = new StudioTaskService();
        var release = Gate();
        var scope = Guid.NewGuid();
        var first = service.Submit(new StudioTask("Open", _ => release.Task) { Resources = ["source"] });
        var ran = false;
        var pending = service.Submit(new StudioTask<int>("Copy", _ =>
        {
            ran = true;
            return Task.FromResult(1);
        }) { ScopeId = scope, RestrictEditing = true, Resources = ["source", "output"] });
        var last = service.Submit(new StudioTask("Save", _ => Task.CompletedTask) { Resources = ["output"] });
        Assert.True(service.IsEditingRestricted(scope));
        Assert.Equal(StudioTaskState.Queued, last.Snapshot.State);
        Assert.True(pending.RequestCancel());
        Assert.True(pending.Completion.IsCanceled);
        Assert.False(service.IsEditingRestricted(scope));
        await last.Completion.WaitAsync(timeout);
        Assert.False(first.Completion.IsCompleted);
        Assert.False(ran);
        release.SetResult();
        await service.DrainAsync().WaitAsync(timeout);
    }

    [Fact]
    public async Task ScopeCancellationAndDrainRespectTheOtherWindowAndUncancellableOperations()
    {
        var service = new StudioTaskService();
        var scope = Guid.NewGuid();
        var other = Guid.NewGuid();
        var release = Gate();
        var releaseOther = Gate();
        var releaseSave = Gate();
        var working = service.Submit(new StudioTask("Open", async context =>
        {
            await release.Task;
            context.CancellationToken.ThrowIfCancellationRequested();
        }) { ScopeId = scope, RestrictEditing = true, Resources = ["document"] });
        var waiting = service.Submit(new StudioTask("Refresh", _ => Task.CompletedTask)
            { ScopeId = scope, Resources = ["document"] });
        var saving = service.Submit(new StudioTask("Save", _ => releaseSave.Task, canCancel: false)
            { ScopeId = scope, RestrictEditing = true });
        var independent = service.Submit(new StudioTask("Export", _ => releaseOther.Task) { ScopeId = other });
        service.CancelScope(scope);
        var drain = service.DrainScopeAsync(scope);
        Assert.Equal(StudioTaskState.Cancelled, waiting.Snapshot.State);
        Assert.Equal(StudioTaskState.Cancelling, working.Snapshot.State);
        Assert.Equal(StudioTaskState.Running, saving.Snapshot.State);
        Assert.Equal(StudioTaskState.Running, independent.Snapshot.State);
        Assert.False(service.IsEditingRestricted(other));
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => working.Completion.WaitAsync(timeout));
        Assert.False(drain.IsCompleted);
        Assert.True(service.IsEditingRestricted(scope));
        releaseSave.SetResult();
        await drain.WaitAsync(timeout);
        Assert.False(service.IsEditingRestricted(scope));
        Assert.False(independent.Completion.IsCompleted);
        releaseOther.SetResult();
        await independent.Completion.WaitAsync(timeout);
    }

    [Fact]
    public async Task QueuedExecutionRestoresSubmitterContextWithoutLeakingChanges()
    {
        var service = new StudioTaskService { MaximumConcurrentTasks = 1 };
        var release = Gate();
        var ambient = new AsyncLocal<string>();
        var caller = SynchronizationContext.Current;
        service.Submit(new StudioTask("Open", async _ =>
        {
            ambient.Value = "worker";
            await release.Task.ConfigureAwait(false);
        }));
        ambient.Value = "submitter";
        var next = service.Submit(new StudioTask("Save", _ =>
        {
            Assert.Equal("submitter", ambient.Value);
            Assert.Same(caller, SynchronizationContext.Current);
            ambient.Value = "next";
            return Task.CompletedTask;
        }));
        ambient.Value = "later";
        release.SetResult();
        await next.Completion.WaitAsync(timeout);
        Assert.Equal("later", ambient.Value);
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
