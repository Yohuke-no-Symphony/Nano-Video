namespace NanoVideo.Application.Tasks;

public enum StudioTaskState
{
    Queued,
    Running,
    Cancelling,
    Committing,
    Succeeded,
    Cancelled,
    Failed
}
