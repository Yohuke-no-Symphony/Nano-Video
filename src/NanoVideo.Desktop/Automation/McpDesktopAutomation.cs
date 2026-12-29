using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Mcp.Protocol;
using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation : IAsyncDisposable, IMcpSettingsService
{
    private static readonly TimeSpan RETENTION = TimeSpan.FromHours(24);
    private readonly StudioHost host;
    private readonly DesktopStartupCoordinator startup;
    private readonly McpProfile profile;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, McpDesktopTool> tools = [];
    private readonly Dictionary<(string Client, Guid Request), McpReceipt> receipts = [];
    private readonly Dictionary<Guid, McpDesktopJob> jobs = [];
    private readonly Dictionary<Guid, SemaphoreSlim> gates = [];

    internal McpDesktopAutomation(StudioHost host, DesktopStartupCoordinator startup, bool connect = true)
    {
        this.host = host;
        this.startup = startup;
        profile = new(host.DirectoryPath);
        Register("list_jobs", McpAccess.Read, "List your jobs. Filter by requestId, projectId or state.",
            Schema("""{"requestId":{"type":"string"},"state":{"type":"string"}}"""), ReadJobsAsync);
        Register("get_job", McpAccess.Read, "Read a job's progress, cancellation status and result.",
            Schema("""{"jobId":{"type":"string"}}""", "jobId"), ReadJobsAsync);
        Register("cancel_job", McpAccess.Write, "Request cancellation. Poll get_job to learn the final state.",
            Schema("""{"jobId":{"type":"string"}}""", "jobId"), ReadJobsAsync);
        RegisterProjects();
        RegisterQueries();
        RegisterEditing();
        host.Automation = this;
        host.SessionsChanged += OnSessionsChanged;
        connectionLoop = connect ? Task.Run(ConnectAsync) : Task.CompletedTask;
    }

    internal McpToolDefinition[] Definitions => tools.Values.Select(item => item.Definition).ToArray();

    partial void RegisterProjects();
    partial void RegisterQueries();
    partial void RegisterEditing();

    private void Register(string name, McpAccess access, string description, object schema, Func<McpCall, Task<object>> handler)
    {
        var optional = name is "project_create" or "project_open" or "list_jobs" or "get_job" or "cancel_job";
        var input = JsonSerializer.SerializeToElement(schema, McpJson.Options);
        tools.Add(name, new(new(name, description, input, access == McpAccess.Read,
            Destructive: name is "project_close" or "project_open" or "project_create" or "apply_edits",
            LongRunning: access is McpAccess.Job or McpAccess.Output, SessionOptional: optional), access, handler));
    }

    internal async Task<McpToolResult> InvokeAsync(McpToolCall request, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!tools.TryGetValue(request.Name, out var tool))
        {
            throw new McpFailure("unknown_tool", "The selected instance does not support this tool.");
        }
        CheckArguments(tool.Definition, request.Arguments);
        Prune(DateTimeOffset.UtcNow);
        if (tool.Definition.ReadOnly)
        {
            return await RunAsync(tool, request, token);
        }
        var requestId = OptionalId(request.Arguments, "requestId") ??
            throw new McpFailure("request_required", "Supply a new requestId UUID for each mutation.");
        var key = (request.ClientId, requestId);
        var digest = McpRequestIdentity.Digest(request);
        if (receipts.TryGetValue(key, out var prior))
        {
            if (prior.Digest != digest)
            {
                throw new McpFailure("request_conflict", "This requestId was already used with different arguments.");
            }
            if (prior.Reply is null)
            {
                throw new McpFailure("result_unknown", "The original receipt expired. Check the project and output before retrying.",
                    new { requestId, expired = true });
            }
            return await prior.Reply.WaitAsync(token);
        }
        var reply = RunAsync(tool, request, token);
        receipts.Add(key, new(digest, reply, DateTimeOffset.UtcNow));
        return await reply;
    }

    private async Task<McpToolResult> RunAsync(McpDesktopTool tool, McpToolCall request, CancellationToken token)
    {
        var args = request.Arguments;
        var instanceId = OptionalId(args, "instanceId");
        var projectId = OptionalId(args, "projectId");
        var windowId = OptionalId(args, "windowId");
        if (instanceId.HasValue && instanceId != host.InstanceId)
        {
            throw new McpFailure("instance_not_found", "The requested instance is unavailable.");
        }
        if (request.Name is "list_jobs" or "get_job" or "cancel_job")
        {
            var jobCall = new McpCall(request, null, (_, _) => { }, token);
            return McpToolResult.From(await tool.Handler(jobCall));
        }
        StudioController? studio = null;
        if (projectId.HasValue)
        {
            studio = host.Sessions.SingleOrDefault(s => s.ProjectId == projectId && (!windowId.HasValue || s.WindowId == windowId))
                ?? throw new McpFailure("project_not_open", "The selected project session is no longer open.");
        }
        else if (!tool.Definition.SessionOptional)
        {
            throw new McpFailure("project_required", "Specify the projectId from list_projects.");
        }
        var write = tool.Access != McpAccess.Read;
        void Check(bool frozen, long? saveBaseRevision)
        {
            if (host.Exiting || lifetime.IsCancellationRequested || studio is not null &&
                (studio.ProjectId != projectId || !host.Sessions.Contains(studio) ||
                 studio.Closing && request.Name is not ("project_close" or "project_open" or "project_create")))
            {
                throw new McpFailure("project_not_open", "The selected project session has changed.");
            }
            if (studio is null || !write || frozen || request.Name == "project_activate")
            {
                return;
            }
            var revision = request.Name == "project_save" ? saveBaseRevision ?? studio.Revision : studio.Revision;
            if (!args.TryGetProperty("expectedRevision", out var value) || value.ValueKind != JsonValueKind.Number ||
                !value.TryGetInt64(out var expected) || expected != revision)
            {
                throw new McpFailure("revision_conflict", "Read the current revision before writing.",
                    new { studio.ProjectId, studio.Revision });
            }
            if (studio.HasDraft)
            {
                throw new McpFailure("pending_draft", "Finish or discard the active draft in NanoVideo.",
                    new { timelineId = studio.Document.TimelineId });
            }
            if (studio.HasPendingRefresh && request.Name != "project_close")
            {
                if (studio.File is { } file)
                {
                    try
                    {
                        ProjectWritePlan.CheckRecovery(file);
                    }
                    catch (ProjectRecoveryException error)
                    {
                        throw Recovery(error);
                    }
                }
                throw new McpFailure("external_changes", "Resolve pending external changes in NanoVideo.");
            }
        }

        Check(false, null);
        var gateId = projectId ?? windowId ?? host.InstanceId;
        if (!gates.TryGetValue(gateId, out var gate))
        {
            gates.Add(gateId, gate = new(1, 1));
        }
        if (tool.Access is McpAccess.Job or McpAccess.Output)
        {
            return QueueJob(request, tool, studio!, Check);
        }
        if (write)
        {
            await gate.WaitAsync(token);
        }
        try
        {
            var call = new McpCall(request, studio, Check, token);
            call.Check();
            if (write && studio?.Operations.IsEditingRestricted == true && request.Name is not ("project_close" or "project_activate"))
            {
                throw new McpFailure("project_busy", "A project operation is still in progress.");
            }
            var result = await tool.Handler(call);
            return Reply(call, result);
        }
        catch (ProjectRecoveryException error)
        {
            throw Recovery(error);
        }
        catch (Exception error) when (error is ArgumentException or JsonException or FormatException or KeyNotFoundException)
        {
            throw new McpFailure("invalid_arguments", error.Message);
        }
        finally
        {
            if (write)
            {
                gate.Release();
            }
        }
    }

    private static McpFailure Recovery(ProjectRecoveryException error) =>
        new("recovery_required", error.Message, new
        {
            error.RecoveryDirectory, error.CommittedPaths, error.RestoredPaths, remainingPaths = error.AffectedPaths
        });

    private McpToolResult Reply(McpCall call, object value)
    {
        if (value is McpToolResult custom)
        {
            return custom;
        }
        var data = JsonSerializer.SerializeToNode(value, McpJson.Options)!.AsObject();
        data.TryAdd("instanceId", JsonValue.Create(host.InstanceId));
        if (call.Target is { } target)
        {
            data.TryAdd("windowId", JsonValue.Create(target.WindowId));
            data.TryAdd("projectId", JsonValue.Create(target.ProjectId));
            data.TryAdd("revision", JsonValue.Create(target.Revision));
            data.TryAdd("hasUnsavedChanges", JsonValue.Create(target.Modified));
            data.TryAdd("hasDraft", JsonValue.Create(target.HasDraft));
            data.TryAdd("hasPendingRefresh", JsonValue.Create(target.HasPendingRefresh));
        }
        if (call.RequestId != "")
        {
            data.TryAdd("requestId", JsonValue.Create(call.RequestId));
        }
        return McpToolResult.From(data);
    }

    public async ValueTask DisposeAsync()
    {
        if (host.Automation != this)
        {
            return;
        }
        host.Automation = null;
        host.SessionsChanged -= OnSessionsChanged;
        await lifetime.CancelAsync();
        foreach (var job in jobs.Values)
        {
            job.Handle.RequestCancel();
        }
        await connectionLoop;
        await Task.WhenAll(jobs.Values.Select(job => job.Handle.Completion)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lifetime.Dispose();
    }
}
