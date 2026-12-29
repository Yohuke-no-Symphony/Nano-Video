using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Mcp.Protocol;
using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    private McpToolResult QueueJob(McpToolCall request, McpDesktopTool tool, StudioController studio, Action<bool, long?> check)
    {
        var job = new McpDesktopJob(request, host.InstanceId, studio.ProjectId);
        var writes = tool.Access == McpAccess.Job;
        var resources = new HashSet<string> { StudioTaskScope.FileResource(studio.File!.Path) };
        if (writes)
        {
            resources.Add($"window:{studio.Operations.Id}");
        }
        if (request.Arguments.TryGetProperty("outputPath", out _))
        {
            resources.Add(StudioTaskScope.FileResource(LocalPath(request.Arguments, "outputPath")));
        }
        job.Handle = host.Tasks.Submit(new StudioTask("Tasks.Mcp", async context =>
        {
            try
            {
                var call = new McpCall(request, studio, check, context.CancellationToken, context);
                call.Check();
                var result = await tool.Handler(call);
                job.Result = Reply(call, result);
            }
            catch (ProjectRecoveryException error)
            {
                var failure = Recovery(error);
                job.Error = new(failure.Code, failure.Message, failure.Details);
                throw;
            }
            catch (McpOperationException error)
            {
                job.Error = new(error.Code, error.Message, error.Details);
                throw;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                job.Error = new("operation_failed", error.Message);
                throw;
            }
        }, studio.Document.Name)
        {
            ScopeId = studio.Operations.Id,
            RestrictEditing = writes,
            Resources = resources
        });
        jobs.Add(job.Handle.Id, job);
        _ = ObserveCompletionAsync(job);
        return McpToolResult.From(new
        {
            jobId = job.Handle.Id, instanceId = host.InstanceId, job.ProjectId, job.RequestId, state = job.Handle.Snapshot.State
        });
    }

    private static async Task ObserveCompletionAsync(McpDesktopJob job)
    {
        await job.Handle.Completion.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        job.FinishedAt = DateTimeOffset.UtcNow;
    }

    private Task<object> ReadJobsAsync(McpCall call)
    {
        if (call.Name == "list_jobs")
        {
            var projectId = OptionalId(call.Args, "projectId");
            var state = OptionalText(call.Args, "state");
            var items = jobs.Values.Where(job => job.ClientId == call.ClientId &&
                (!projectId.HasValue || projectId == job.ProjectId) &&
                (call.RequestId == "" || call.RequestId == job.RequestId) &&
                (state is null || job.Handle.Snapshot.State.ToString().Equals(state, StringComparison.OrdinalIgnoreCase)));
            return Task.FromResult<object>(new { jobs = items.Select(job => job.Describe()) });
        }
        if (!jobs.TryGetValue(Id(call.Args, "jobId"), out var found) || found.ClientId != call.ClientId)
        {
            throw new McpFailure("job_not_found", "The selected job is not available to this client.");
        }
        if (call.Name == "cancel_job")
        {
            var accepted = found.Handle.RequestCancel();
            return Task.FromResult<object>(new { accepted, state = found.Handle.Snapshot.State, jobId = found.Handle.Id });
        }
        return Task.FromResult(found.Describe());
    }

    internal void Prune(DateTimeOffset now)
    {
        var before = now - RETENTION;
        foreach (var id in jobs.Where(entry => entry.Value.FinishedAt < before).Select(entry => entry.Key).ToArray())
        {
            jobs.Remove(id);
        }
        foreach (var entry in receipts.Where(entry => entry.Value.CreatedAt < before && entry.Value.Reply is { IsCompleted: true }).ToArray())
        {
            // Keep the digest so an old request ID can never start a second operation in this instance.
            receipts[entry.Key] = entry.Value with { Reply = null };
        }
    }
}
