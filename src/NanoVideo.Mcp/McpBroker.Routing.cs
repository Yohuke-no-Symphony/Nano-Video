using System.Text.Json;
using ModelContextProtocol.Protocol;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Mcp;

internal sealed partial class McpBroker
{
    private readonly SemaphoreSlim routing = new(1, 1);

    internal IList<Tool> GetToolCatalog() => McpBrokerTools.BUILT_INS
        .Select(tool => McpBrokerTools.ToTool(tool, true))
        .Concat(peers.Values.OrderBy(peer => peer.Registration.InstanceId).SelectMany(peer => peer.Tools)
            .DistinctBy(tool => tool.Name).Select(tool => McpBrokerTools.ToTool(tool, false))).ToArray();

    internal bool IsHttpEnabled(int port) => Volatile.Read(ref preferences) is { Enabled: true } current && current.Port == port;

    internal async Task<McpToolResult> CallToolAsync(McpToolCall call, CancellationToken token)
    {
        var settings = Volatile.Read(ref preferences);
        if (call.Name == "get_creation_requirements")
        {
            return McpToolResult.From(new { settings.CreationRequirements, settings.RequirementsRevision });
        }
        if (call.Name == "list_projects")
        {
            await RefreshRegistrationsAsync(token).ConfigureAwait(false);
            var instances = peers.Values.Select(peer => new
            {
                peer.Registration.InstanceId,
                peer.Registration.ProcessId,
                peer.Registration.Version,
                peer.Registration.Windows,
                capabilities = peer.Tools.Select(tool => tool.Name)
            }).OrderBy(item => item.InstanceId).ToArray();
            var projects = instances.SelectMany(instance => instance.Windows.Where(w => w.ProjectId.HasValue)
                .Select(w => new
                {
                    instance.InstanceId, w.WindowId, w.ProjectId, w.Name, w.Path, w.TimelineId, w.Revision,
                    w.HasUnsavedChanges, w.HasDraft, w.Closing, w.HasPendingRefresh
                }));
            return McpToolResult.From(new { instances, projects, settings.RequirementsRevision });
        }

        var instanceId = McpBrokerTools.OptionalId(call.Arguments, "instanceId");
        var projectId = McpBrokerTools.OptionalId(call.Arguments, "projectId");
        var windowId = McpBrokerTools.OptionalId(call.Arguments, "windowId");
        if (call.Name is "list_jobs" or "get_job" or "cancel_job")
        {
            return await QueryJobsAsync(call, instanceId, token).ConfigureAwait(false);
        }
        var tool = peers.Values.SelectMany(peer => peer.Tools).FirstOrDefault(item => item.Name == call.Name)
            ?? throw new McpOperationException("unknown_tool", "The requested tool is not available.");
        if (projectId is null && instanceId is null)
        {
            throw new McpOperationException("project_required", "Choose an instance and window or a project from list_projects.");
        }
        var peer = tool.ReadOnly ? await FindAsync(instanceId, projectId, windowId, token).ConfigureAwait(false)
            : await MutationOwnerAsync(call, instanceId, projectId, windowId, token).ConfigureAwait(false);
        if (peer.Tools.All(item => item.Name != call.Name))
        {
            throw new McpOperationException("unknown_tool", "The selected instance does not support this tool.");
        }
        return await peer.Connection.CallAsync<McpToolResult>("call_tool", call, token).ConfigureAwait(false);
    }

    private async Task<McpDesktopPeer> FindAsync(Guid? instanceId, Guid? projectId, Guid? windowId, CancellationToken token)
    {
        McpDesktopPeer[] Matches() => peers.Values.Where(peer =>
            (!instanceId.HasValue || peer.Registration.InstanceId == instanceId) &&
            (!projectId.HasValue && !windowId.HasValue || peer.Registration.Windows.Any(w =>
                (!projectId.HasValue || w.ProjectId == projectId) && (!windowId.HasValue || w.WindowId == windowId)))).ToArray();
        var targets = Matches();
        if (targets.Length == 0)
        {
            await RefreshRegistrationsAsync(token).ConfigureAwait(false);
            targets = Matches();
        }
        return targets.Length switch
        {
            1 => targets[0],
            0 => throw new McpOperationException("project_not_open", "The selected project or window is no longer open."),
            _ => throw new McpOperationException("target_ambiguous", "Specify the target instance and window.")
        };
    }

    private async Task<McpDesktopPeer> MutationOwnerAsync(McpToolCall call, Guid? instanceId, Guid? projectId,
        Guid? windowId, CancellationToken token)
    {
        var requestId = McpBrokerTools.OptionalId(call.Arguments, "requestId")
            ?? throw new McpOperationException("request_required", "Supply a new requestId UUID for each mutation.");
        var digest = McpRequestIdentity.Digest(call);
        // A broker restart must not replay a command against a new desktop after a lost response.
        var file = Path.Combine(profile.DirectoryPath, "requests", call.ClientId, requestId.ToString("N") + ".json");
        await routing.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (File.Exists(file))
            {
                var receipt = JsonSerializer.Deserialize<McpRequestRoute>(await File.ReadAllBytesAsync(file, token).ConfigureAwait(false));
                if (receipt?.Digest != digest)
                {
                    throw new McpOperationException("request_conflict", "This requestId was used with different arguments.");
                }
                return peers.Values.FirstOrDefault(peer => peer.Registration.InstanceId == receipt.InstanceId)
                    ?? throw new McpOperationException("result_unknown", "The original instance exited. Verify the project and output before retrying.");
            }
            var owner = await FindAsync(instanceId, projectId, windowId, token).ConfigureAwait(false);
            var route = new McpRequestRoute(owner.Registration.InstanceId, digest);
            await McpSettingsFile.WritePrivateFileAsync(file, JsonSerializer.SerializeToUtf8Bytes(route), token).ConfigureAwait(false);
            return owner;
        }
        finally
        {
            routing.Release();
        }
    }

    private async Task<McpToolResult> QueryJobsAsync(McpToolCall call, Guid? instanceId, CancellationToken token)
    {
        var jobs = new List<JsonElement>();
        foreach (var peer in peers.Values.Where(peer => (!instanceId.HasValue || peer.Registration.InstanceId == instanceId) &&
                     peer.Tools.Any(tool => tool.Name == call.Name)))
        {
            try
            {
                var result = await peer.Connection.CallAsync<McpToolResult>("call_tool", call, token).ConfigureAwait(false);
                if (call.Name != "list_jobs")
                {
                    return result;
                }
                jobs.AddRange(result.Data.GetProperty("jobs").EnumerateArray());
            }
            catch (McpOperationException error) when (error.Code == "job_not_found")
            {
            }
        }
        if (call.Name == "list_jobs")
        {
            return McpToolResult.From(new { jobs });
        }
        throw new McpOperationException("job_not_found", "The requested job is not available to this client.");
    }
}
