namespace NanoVideo.Application.Tasks;

/// <summary>仅保留界面所需的不可变信息，不持有任务委托、返回值或异常对象。</summary>
public sealed record StudioTaskSnapshot(Guid Id, string Name, string? ScopeDisplayName, StudioTaskState State,
    bool CanCancel, StudioTaskProgress Progress, string? ErrorSummary = null, Guid? ScopeId = null)
{
    public bool IsFinished => State is StudioTaskState.Succeeded or StudioTaskState.Cancelled or StudioTaskState.Failed;
}
