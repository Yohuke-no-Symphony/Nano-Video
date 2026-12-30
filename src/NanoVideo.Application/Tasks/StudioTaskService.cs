namespace NanoVideo.Application.Tasks;

public sealed class StudioTaskService : IStudioTaskService
{
    public const int DEFAULT_CONCURRENCY = 4;
    public const int MAX_CONCURRENCY = 32;

    private const int HISTORY_LIMIT = 50;
    private readonly Lock gate = new();
    private readonly List<StudioTaskEntry> active = [];
    private readonly LinkedList<StudioTaskSnapshot> history = new();
    private int maximumConcurrentTasks = DEFAULT_CONCURRENCY;

    public event EventHandler? Changed;

    public int MaximumConcurrentTasks
    {
        get
        {
            lock (gate)
            {
                return maximumConcurrentTasks;
            }
        }
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MAX_CONCURRENCY);
            List<StudioTaskEntry> ready;
            lock (gate)
            {
                if (value == maximumConcurrentTasks)
                {
                    return;
                }
                maximumConcurrentTasks = value;
                ready = ScheduleUnderLock();
            }
            Publish(ready);
        }
    }

    public StudioTaskHandle Submit(StudioTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return SubmitCore<object?>(task, async context =>
        {
            await task.Execute(context).ConfigureAwait(false);
            return null;
        });
    }

    public StudioTaskHandle<T> Submit<T>(StudioTask<T> task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return SubmitCore(task, task.ExecuteResult);
    }

    public IReadOnlyList<StudioTaskSnapshot> GetSnapshots()
    {
        lock (gate)
        {
            return [.. active.Select(entry => entry.Handle.Snapshot), .. history];
        }
    }

    public bool IsEditingRestricted(Guid scopeId)
    {
        lock (gate)
        {
            return active.Any(entry => entry.RestrictEditing && entry.Handle.Snapshot.ScopeId == scopeId);
        }
    }

    public bool RequestCancel(Guid id) => Cancel(entry => entry.Handle.Id == id);

    public void CancelScope(Guid scopeId) => Cancel(entry => entry.Handle.Snapshot.ScopeId == scopeId);

    public Task FinishEditsAsync(Guid scopeId)
    {
        bool IsEdit(StudioTaskEntry entry) => entry.RestrictEditing && entry.Handle.Snapshot.ScopeId == scopeId;
        Cancel(IsEdit);
        return DrainAsync(IsEdit, CancellationToken.None);
    }

    private bool Cancel(Func<StudioTaskEntry, bool> matches)
    {
        List<StudioTaskEntry> ready;
        List<StudioTaskEntry> removed = [];
        lock (gate)
        {
            var targets = active.Where(entry => entry.Handle.Snapshot.CanCancel && matches(entry)).ToArray();
            if (targets.Length == 0)
            {
                return false;
            }

            foreach (var entry in targets)
            {
                var handle = entry.Handle;
                if (handle.Snapshot.State == StudioTaskState.Queued)
                {
                    FinishUnderLock(entry, StudioTaskState.Cancelled, null);
                    entry.CancelQueued();
                    removed.Add(entry);
                    continue;
                }

                handle.Update(handle.Snapshot with { State = StudioTaskState.Cancelling, CanCancel = false });
                // CancelAsync marks the token synchronously and runs callbacks outside the lock. Starting a commit and accepting cancellation are mutually exclusive.
                handle.CancellationCallbacks = handle.Cancellation.CancelAsync();
            }
            ready = ScheduleUnderLock();
        }
        foreach (var entry in removed)
        {
            entry.Ready.SetResult(false);
        }
        Publish(ready);
        return true;
    }

    public void ClearHistory()
    {
        lock (gate)
        {
            history.Clear();
        }
        NotifyChanged();
    }

    public Task DrainAsync(CancellationToken cancellationToken = default) => DrainAsync(_ => true, cancellationToken);

    public Task DrainScopeAsync(Guid scopeId, CancellationToken cancellationToken = default) =>
        DrainAsync(entry => entry.Handle.Snapshot.ScopeId == scopeId, cancellationToken);

    private Task DrainAsync(Func<StudioTaskEntry, bool> matches, CancellationToken cancellationToken)
    {
        Task[] completions;
        lock (gate)
        {
            completions = active.Where(matches).Select(entry => entry.Handle.Completion).ToArray();
        }
        return WaitForCleanupAsync(completions).WaitAsync(cancellationToken);
    }

    internal void EnterCommit(StudioTaskHandle handle)
    {
        lock (gate)
        {
            if (handle.Snapshot.State == StudioTaskState.Cancelling)
            {
                throw new OperationCanceledException(handle.Cancellation.Token);
            }
            if (handle.Snapshot.State != StudioTaskState.Running)
            {
                throw new InvalidOperationException("Only a running task can enter commit.");
            }
            handle.Update(handle.Snapshot with { State = StudioTaskState.Committing, CanCancel = false });
        }
        NotifyChanged();
    }

    internal void ReportProgress(StudioTaskHandle handle, StudioTaskProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        lock (gate)
        {
            if (handle.Snapshot.IsFinished || handle.Snapshot.Progress == progress)
            {
                return;
            }
            handle.Update(handle.Snapshot with { Progress = progress });
        }
        NotifyChanged();
    }

    private StudioTaskHandle<T> SubmitCore<T>(StudioTask task, Func<StudioTaskContext, Task<T>> execute)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(task.Name);
        ArgumentNullException.ThrowIfNull(task.Resources);
        if (task.RestrictEditing && task.ScopeId is null)
        {
            throw new ArgumentException("An editing restriction requires an owning scope.", nameof(task));
        }
        var snapshot = new StudioTaskSnapshot(Guid.NewGuid(), task.Name, task.ScopeDisplayName,
            StudioTaskState.Queued, task.CanCancel, new(), ScopeId: task.ScopeId);
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = new StudioTaskHandle<T>(this, snapshot, completion.Task);
        var entry = new StudioTaskEntry(task, handle, () => completion.SetCanceled());
        if (entry.Resources.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Task resource keys cannot be empty.", nameof(task));
        }
        List<StudioTaskEntry> ready;
        lock (gate)
        {
            active.Add(entry);
            ready = ScheduleUnderLock();
        }
        Publish(ready);
        _ = ExecuteAsync(entry, execute, completion);
        return handle;
    }

    private List<StudioTaskEntry> ScheduleUnderLock()
    {
        List<StudioTaskEntry> ready = [];
        var available = maximumConcurrentTasks;
        var reserved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in active)
        {
            if (entry.Handle.Snapshot.State != StudioTaskState.Queued)
            {
                available--;
                reserved.UnionWith(entry.Resources);
            }
        }
        foreach (var entry in active)
        {
            if (available <= 0)
            {
                break;
            }
            var handle = entry.Handle;
            if (handle.Snapshot.State != StudioTaskState.Queued)
            {
                continue;
            }
            if (!reserved.Overlaps(entry.Resources))
            {
                handle.Update(handle.Snapshot with { State = StudioTaskState.Running });
                ready.Add(entry);
                available--;
            }
            // Waiting tasks reserve all their resources. Unrelated tasks may pass them, while later tasks needing the same resources must wait.
            reserved.UnionWith(entry.Resources);
        }
        return ready;
    }

    private void Publish(List<StudioTaskEntry> ready)
    {
        NotifyChanged();
        foreach (var entry in ready)
        {
            entry.Ready.SetResult(true);
        }
    }

    private async Task ExecuteAsync<T>(StudioTaskEntry entry, Func<StudioTaskContext, Task<T>> execute,
        TaskCompletionSource<T> completion)
    {
        // Run ready tasks immediately. Await resumes queued tasks in the submitter's context.
        var submitter = SynchronizationContext.Current;
        if (!await entry.Ready.Task)
        {
            return;
        }
        var handle = entry.Handle;
        T? result = default;
        Exception? error = null;
        try
        {
            var context = new StudioTaskContext(this, handle);
            context.CancellationToken.ThrowIfCancellationRequested();
            result = await InvokeAsync(submitter, execute, context).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        lock (gate)
        {
            handle.Update(handle.Snapshot with { CanCancel = false });
        }
        try
        {
            await handle.CancellationCallbacks.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        // Cancellation is a request. Keep a successful result even if cancellation arrives late.
        var state = error switch
        {
            null => StudioTaskState.Succeeded,
            OperationCanceledException => StudioTaskState.Cancelled,
            _ => StudioTaskState.Failed
        };
        var summary = state == StudioTaskState.Failed ? ErrorSummary(error!) : null;
        List<StudioTaskEntry> ready;
        lock (gate)
        {
            FinishUnderLock(entry, state, summary);
            ready = ScheduleUnderLock();
            if (error is OperationCanceledException cancelled)
            {
                completion.SetCanceled(cancelled.CancellationToken);
            }
            else if (error is not null)
            {
                completion.SetException(error);
            }
            else
            {
                completion.SetResult(result!);
            }
        }
        Publish(ready);
    }

    private static async Task<T> InvokeAsync<T>(SynchronizationContext? submitter,
        Func<StudioTaskContext, Task<T>> execute, StudioTaskContext context)
    {
        // Some Post implementations only schedule work. Isolate changes to Current from the caller's environment.
        var previous = SynchronizationContext.Current;
        Task<T> operation;
        try
        {
            SynchronizationContext.SetSynchronizationContext(submitter);
            operation = execute(context);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
        return await operation.ConfigureAwait(false);
    }

    private void FinishUnderLock(StudioTaskEntry entry, StudioTaskState state, string? summary)
    {
        var handle = entry.Handle;
        handle.Update(handle.Snapshot with { State = state, CanCancel = false, ErrorSummary = summary });
        handle.Cancellation.Dispose();
        active.Remove(entry);
        if (entry.KeepHistory || state == StudioTaskState.Failed)
        {
            history.AddFirst(handle.Snapshot);
            if (history.Count > HISTORY_LIMIT)
            {
                history.RemoveLast();
            }
        }
    }

    private static string ErrorSummary(Exception error)
    {
        try
        {
            return error.Message;
        }
        catch (Exception)
        {
            // External exceptions can override Message. Finish the task even if reading that property throws.
            return error.GetType().Name;
        }
    }

    private static async Task WaitForCleanupAsync(Task[] completions)
    {
        // Individual handles carry task errors so the window can still wait for resource cleanup.
        await Task.WhenAll(completions).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private void NotifyChanged()
    {
        foreach (var observer in Delegate.EnumerateInvocationList(Changed))
        {
            try
            {
                observer(this, EventArgs.Empty);
            }
            catch (Exception)
            {
                // An exception in one window's subscriber must allow tasks and other windows to keep updating.
            }
        }
    }
}
