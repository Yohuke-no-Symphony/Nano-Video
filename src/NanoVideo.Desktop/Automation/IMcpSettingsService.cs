using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal interface IMcpSettingsService
{
    Task<McpServiceStatus> GetStatusAsync(CancellationToken token);
    Task<McpServiceStatus> SaveSettingsAsync(McpPreferencesChange preferences, CancellationToken token);
    Task<McpServiceStatus> RegisterClientAsync(McpClientCredential credential, CancellationToken token);
    Task<McpServiceStatus> RevokeClientAsync(string clientId, CancellationToken token);
}
