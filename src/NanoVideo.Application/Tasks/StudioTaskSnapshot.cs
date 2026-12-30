namespace NanoVideo.Application.Tasks;

/// <summary>Holds only immutable data required by the UI and releases task delegates, results and exceptions.</summary>
public sealed record StudioTaskSnapshot(Guid Id, string Name, string? ScopeDisplayName, StudioTaskState State,
    bool CanCancel, StudioTaskProgress Progress, string? ErrorSummary = null, Guid? ScopeId = null)
{
    public bool IsFinished => State is StudioTaskState.Succeeded or StudioTaskState.Cancelled or StudioTaskState.Failed;
}
