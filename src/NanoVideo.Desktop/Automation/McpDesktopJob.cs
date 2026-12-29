using NanoVideo.Application.Tasks;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal sealed class McpDesktopJob(McpToolCall request, Guid instanceId, Guid? projectId)
{
    public string ClientId => request.ClientId;
    public Guid? ProjectId => projectId;
    public string RequestId => McpInputs.Text(request.Arguments, "requestId");
    public StudioTaskHandle Handle { get; set; } = null!;
    public McpToolResult? Result { get; set; }
    public McpError? Error { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    public object Describe()
    {
        var snapshot = Handle.Snapshot;
        return new
        {
            jobId = Handle.Id, instanceId, ProjectId, RequestId, tool = request.Name,
            state = snapshot.State, stage = snapshot.Progress.Detail ?? snapshot.Progress.Stage,
            progress = snapshot.State == StudioTaskState.Succeeded ? 1d : snapshot.Progress.Fraction,
            canCancel = snapshot.CanCancel && !snapshot.IsFinished,
            result = Result?.Data, error = Error, FinishedAt
        };
    }
}
