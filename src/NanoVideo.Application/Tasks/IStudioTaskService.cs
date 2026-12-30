namespace NanoVideo.Application.Tasks;

/// <summary>Tracks tasks shared across workbench windows.</summary>
public interface IStudioTaskService
{
    // Background threads may report progress. UI subscribers must dispatch to the UI thread.
    event EventHandler? Changed;

    int MaximumConcurrentTasks { get; set; }

    StudioTaskHandle Submit(StudioTask task);
    StudioTaskHandle<T> Submit<T>(StudioTask<T> task);
    IReadOnlyList<StudioTaskSnapshot> GetSnapshots();
    bool RequestCancel(Guid id);
    void ClearHistory();

    /// <summary>Tasks that restrict editing reserve their window from queue entry through cleanup.</summary>
    bool IsEditingRestricted(Guid scopeId);

    /// <summary>Stops cancelable edits and waits for pending writes before confirming closure. Running previews and exports continue.</summary>
    Task FinishEditsAsync(Guid scopeId);

    void CancelScope(Guid scopeId);
    Task DrainScopeAsync(Guid scopeId, CancellationToken cancellationToken = default);

    /// <summary>Waits for cleanup of all currently submitted jobs. Canceling the wait leaves running jobs untouched.</summary>
    Task DrainAsync(CancellationToken cancellationToken = default);
}
