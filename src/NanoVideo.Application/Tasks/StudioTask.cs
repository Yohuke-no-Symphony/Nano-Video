namespace NanoVideo.Application.Tasks;

/// <summary>在提交方的同步上下文启动。后台计算由任务本身安排。</summary>
public class StudioTask(string name, Func<StudioTaskContext, Task> execute, string? scopeDisplayName = null,
    bool canCancel = true, bool keepHistory = true)
{
    public string Name { get; } = name;
    public string? ScopeDisplayName { get; } = scopeDisplayName;
    public bool CanCancel { get; } = canCancel;
    public bool KeepHistory { get; } = keepHistory;
    public Guid? ScopeId { get; init; }
    public bool RestrictEditing { get; init; }
    public IReadOnlyCollection<string> Resources { get; init; } = [];
    internal Func<StudioTaskContext, Task> Execute { get; } = execute ?? throw new ArgumentNullException(nameof(execute));
}
