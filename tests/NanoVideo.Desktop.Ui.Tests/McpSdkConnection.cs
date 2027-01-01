using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ModelContextProtocol.Client;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class McpSdkConnection
{
    public static async Task<(McpClient Client, Uri Address, string Authorization)> RegisterAsync(
        McpHarnessRegistration registration, McpHarnessInstallation harness, McpPreferences settings, CancellationToken token)
    {
        await registration.RegisterAsync(harness, settings, token);
        using var configuration = JsonDocument.Parse(await File.ReadAllBytesAsync(harness.ConfigPath, token));
        var server = configuration.RootElement.GetProperty("mcpServers").GetProperty("nanovideo");
        var authorization = server.GetProperty("headers").GetProperty("Authorization").GetString()!;
        var address = new Uri(server.GetProperty("url").GetString()!);
        Assert.Equal(settings.Endpoint, address.AbsoluteUri);
        var transport = new HttpClientTransport(new()
        {
            Endpoint = address, TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = authorization }
        });
        var client = await McpClient.CreateAsync(transport, new() { ProtocolVersion = "2026-07-28" }, cancellationToken: token);
        return (client, address, authorization);
    }

    public static async Task ReadyAsync(McpDesktopAutomation service, CancellationToken token)
    {
        while (true)
        {
            try
            {
                var status = await service.GetStatusAsync(token);
                Assert.True(status.Listening, status.Error);
                return;
            }
            catch (McpOperationException error) when (error.Code == "service_unavailable")
            {
                await Task.Delay(40, token);
            }
        }
    }

    public static async Task WaitForShutdownAsync(McpProfile profile, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        while (File.Exists(profile.BrokerLockPath))
        {
            try
            {
                using var released = new FileStream(profile.BrokerLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return;
            }
            catch (IOException)
            {
                await Task.Delay(80, deadline.Token);
            }
        }
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
