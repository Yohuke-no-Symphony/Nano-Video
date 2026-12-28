namespace NanoVideo.Application.Tasks;

internal sealed class StudioTaskEntry(StudioTask task, StudioTaskHandle handle, Action cancelQueued)
{
    public StudioTaskHandle Handle { get; } = handle;
    public bool RestrictEditing { get; } = task.RestrictEditing;
    public bool KeepHistory { get; } = task.KeepHistory;
    public string[] Resources { get; } = task.Resources.ToArray();
    public Action CancelQueued { get; } = cancelQueued;
    public TaskCompletionSource<bool> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
