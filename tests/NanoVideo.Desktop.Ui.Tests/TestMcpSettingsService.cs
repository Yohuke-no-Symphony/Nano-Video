using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Ui.Tests;

internal sealed class TestMcpSettingsService : IMcpSettingsService
{
    public McpPreferences Settings { get; set; } = new();
    public List<McpRegisteredClient> Clients { get; } = [];
    public Exception? Failure { get; set; }
    public Task? Delay { get; set; }
    public int Writes { get; private set; }

    public Task<McpServiceStatus> GetStatusAsync(CancellationToken token) =>
        Task.FromResult(new McpServiceStatus(Settings, Settings.Enabled, null, Clients.ToArray()));

    public async Task<McpServiceStatus> SaveSettingsAsync(McpPreferencesChange preferences, CancellationToken token)
    {
        await (Delay ?? Task.CompletedTask).WaitAsync(token);
        if (Failure is not null)
        {
            throw Failure;
        }
        if (preferences.Expected != Settings)
        {
            throw new McpOperationException("settings_conflict", "Refresh settings.");
        }
        Writes++;
        Settings = preferences.Value with
        {
            Revision = Settings.Revision + 1,
            RequirementsRevision = Settings.RequirementsRevision +
                (Settings.CreationRequirements == preferences.Value.CreationRequirements ? 0 : 1)
        };
        return await GetStatusAsync(token);
    }

    public Task<McpServiceStatus> RegisterClientAsync(McpClientCredential credential, CancellationToken token)
    {
        if (Failure is not null)
        {
            throw Failure;
        }
        Clients.RemoveAll(row => row.ClientId == credential.ClientId);
        Clients.Add(new(credential.ClientId, credential.Port, false));
        return GetStatusAsync(token);
    }

    public Task<McpServiceStatus> RevokeClientAsync(string clientId, CancellationToken token)
    {
        Clients.RemoveAll(row => row.ClientId == clientId);
        return GetStatusAsync(token);
    }

    public static IReadOnlyList<McpHarnessInstallation> Discover(string folder) =>
        McpHarnessDiscovery.Read(folder, folder, _ => null)
            .Select(row => row with { Installed = row.Id is "codex" or "dsh-web" or "claude" }).ToArray();
}
