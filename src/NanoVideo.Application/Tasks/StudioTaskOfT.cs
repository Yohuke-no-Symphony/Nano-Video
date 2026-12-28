namespace NanoVideo.Application.Tasks;

public sealed class StudioTask<T>(string name, Func<StudioTaskContext, Task<T>> execute,
    string? scopeDisplayName = null, bool canCancel = true, bool keepHistory = true)
    : StudioTask(name, execute, scopeDisplayName, canCancel, keepHistory)
{
    internal Func<StudioTaskContext, Task<T>> ExecuteResult { get; } = execute;
}
