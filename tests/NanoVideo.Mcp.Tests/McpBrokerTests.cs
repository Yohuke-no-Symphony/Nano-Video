using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using ModelContextProtocol.Client;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Mcp.Tests;

public sealed class McpBrokerTests : IAsyncLifetime
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-mcp-");
    private readonly CancellationTokenSource lifetime = new(TimeSpan.FromSeconds(40));
    private readonly List<McpPipeConnection> pipes = [];
    private readonly McpProfile profile;
    private readonly McpBroker broker;
    private readonly McpPreferences settings;
    private Task running = Task.CompletedTask;
    private CancellationToken Token => lifetime.Token;

    public McpBrokerTests()
    {
        profile = new(folder.FullName);
        profile.EnsurePrivateDirectory();
        settings = new(FreePort(), "Use restrained transitions.");
        broker = new(profile);
    }

    public async Task InitializeAsync()
    {
        await McpSettingsFile.WriteAsync(profile, settings, Token);
        running = broker.RunAsync(Token);
    }

    public async Task DisposeAsync()
    {
        await lifetime.CancelAsync();
        foreach (var pipe in pipes)
        {
            await pipe.DisposeAsync();
        }
        try
        {
            await running;
        }
        catch (OperationCanceledException) when (Token.IsCancellationRequested)
        {
        }
        lifetime.Dispose();
        folder.Delete(true);
    }

    private static int FreePort()
    {
        using var endpoint = new TcpListener(IPAddress.Loopback, 0);
        endpoint.Start();
        return ((IPEndPoint)endpoint.LocalEndpoint).Port;
    }

    private static McpRegistration Desktop(params McpWindow[] windows) =>
        new(McpProfile.PIPE_VERSION, Guid.NewGuid(), Environment.ProcessId, windows);

    private static McpWindow Project() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Name", null, 4, Guid.NewGuid(), true, false, false, false);

    private async Task<McpPipeConnection> ConnectAsync(McpRegistration desktop, params string[] capabilities)
    {
        var stream = new NamedPipeClientStream(".", profile.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await stream.ConnectAsync(Token);
        var pipe = new McpPipeConnection(stream, (_, method, data, _) => Task.FromResult<object?>(method switch
        {
            "get_registration" => desktop,
            "call_tool" => McpToolResult.From(new { desktop.InstanceId, client = data.GetProperty("clientId").GetString() }),
            _ => throw new InvalidOperationException(method)
        }));
        pipes.Add(pipe);
        var tools = capabilities.Select(name => new McpToolDefinition(name, name, McpJson.Schema("{}"), name != "apply_edits"));
        Assert.True(await pipe.CallAsync<bool>("hello", new McpDesktopHello(desktop, tools.ToArray()), Token));
        return pipe;
    }

    [Theory]
    [InlineData("2025-11-25")]
    [InlineData("2026-07-28")]
    public async Task AuthorizedSdkSessionsDiscoverWindowsAndRevokeImmediately(string protocol)
    {
        var first = Desktop(Project(), Project());
        var second = Desktop(new McpWindow(Guid.NewGuid(), null, null, null, 0, null, false, false, false, false));
        var pipe = await ConnectAsync(first, "get_project");
        await ConnectAsync(second, "list_assets");
        using var http = new HttpClient();
        using var notAuthorized = await http.GetAsync(settings.Endpoint, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, notAuthorized.StatusCode);
        var token = "sample." + RandomNumberGenerator.GetHexString(43);
        var registration = new McpClientCredential("sample", token, settings.Port);
        await pipe.CallAsync<McpServiceStatus>("register_client", registration, Token);
        Assert.DoesNotContain(token, await File.ReadAllTextAsync(profile.CredentialsPath, Token));
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        using var invalidHost = new HttpRequestMessage(HttpMethod.Get, settings.Endpoint);
        invalidHost.Headers.Host = "invalid.local";
        using var badHost = await http.SendAsync(invalidHost, Token);
        Assert.Equal(HttpStatusCode.Forbidden, badHost.StatusCode);
        using var invalidOrigin = new HttpRequestMessage(HttpMethod.Get, settings.Endpoint);
        invalidOrigin.Headers.Add("Origin", "https://invalid.local");
        using var badOrigin = await http.SendAsync(invalidOrigin, Token);
        Assert.Equal(HttpStatusCode.Forbidden, badOrigin.StatusCode);
        var transport = new HttpClientTransport(new()
        {
            Endpoint = new Uri(settings.Endpoint),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token }
        });
        await using (var client = await McpClient.CreateAsync(transport, new() { ProtocolVersion = protocol }, cancellationToken: Token))
        {
            var tools = await client.ListToolsAsync(cancellationToken: Token);
            Assert.Contains(tools, tool => tool.Name == "get_project");
            Assert.Contains(tools, tool => tool.Name == "list_assets");
            Assert.DoesNotContain(tools, tool => tool.Name == "apply_edits");
            var status = await pipe.CallAsync<McpServiceStatus>("get_status", cancellationToken: Token);
            Assert.False(Assert.Single(status.Clients).HasConnected);
            var reply = await client.CallToolAsync("list_projects", cancellationToken: Token);
            Assert.NotNull(reply.StructuredContent);
            var listed = reply.StructuredContent.Value;
            Assert.Equal(2, listed.GetProperty("instances").GetArrayLength());
            Assert.Equal(2, listed.GetProperty("projects").GetArrayLength());
            Assert.DoesNotContain(settings.CreationRequirements, listed.GetRawText());
            var requirements = await client.CallToolAsync("get_creation_requirements", cancellationToken: Token);
            Assert.Equal(settings.CreationRequirements,
                requirements.StructuredContent!.Value.GetProperty("creationRequirements").GetString());
            var target = first.Windows[1];
            var result = await client.CallToolAsync("get_project", new Dictionary<string, object?>
            {
                ["projectId"] = target.ProjectId,
                ["windowId"] = target.WindowId
            }, cancellationToken: Token);
            Assert.Equal(first.InstanceId, result.StructuredContent!.Value.GetProperty("instanceId").GetGuid());
            var wrong = await client.CallToolAsync("get_project", new Dictionary<string, object?>
            {
                ["projectId"] = target.ProjectId,
                ["windowId"] = first.Windows[0].WindowId
            }, cancellationToken: Token);
            Assert.True(wrong.IsError);
            var verified = await pipe.CallAsync<McpServiceStatus>("get_status", cancellationToken: Token);
            Assert.True(Assert.Single(verified.Clients).HasConnected);
        }
        await pipe.CallAsync<McpServiceStatus>("revoke_client", registration.ClientId, Token);
        using var revoked = await http.GetAsync(settings.Endpoint, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Fact]
    public async Task SettingsAreAtomicAndRejectStaleChangesOrConflictingPorts()
    {
        var pipe = await ConnectAsync(Desktop());
        using var busy = new TcpListener(IPAddress.Loopback, 0);
        busy.Start();
        var invalid = settings with { Port = ((IPEndPoint)busy.LocalEndpoint).Port };
        var failure = await Assert.ThrowsAsync<McpOperationException>(() => pipe.CallAsync<McpServiceStatus>(
            "save_settings", new McpPreferencesChange(settings, invalid), Token));
        Assert.Equal("port_unavailable", failure.Code);
        Assert.Equal(settings, await McpSettingsFile.ReadAsync(profile, Token));
        Assert.True(broker.IsHttpEnabled(settings.Port));
        var next = settings with { Port = FreePort(), CreationRequirements = "" };
        var saved = await pipe.CallAsync<McpServiceStatus>("save_settings", new McpPreferencesChange(settings, next), Token);
        Assert.True(saved.Listening);
        Assert.Equal(1, saved.Preferences.RequirementsRevision);
        Assert.Equal("", saved.Preferences.CreationRequirements);
        var stale = await Assert.ThrowsAsync<McpOperationException>(() => pipe.CallAsync<McpServiceStatus>(
            "save_settings", new McpPreferencesChange(settings, settings), Token));
        Assert.Equal("settings_conflict", stale.Code);
        var stopped = await pipe.CallAsync<McpServiceStatus>("save_settings",
            new McpPreferencesChange(saved.Preferences, saved.Preferences with { Enabled = false }), Token);
        Assert.False(stopped.Listening);
        Assert.Equal(stopped.Preferences, await McpSettingsFile.ReadAsync(profile, Token));
    }

    [Fact]
    public async Task VersionMismatchAndDuplicateRequestTargetChangesAreRejected()
    {
        var bad = await Assert.ThrowsAsync<McpOperationException>(() => ConnectAsync(Desktop() with { Version = 0 }));
        Assert.Equal("version_mismatch", bad.Code);
        var first = Desktop(Project());
        var second = Desktop(Project());
        await ConnectAsync(first, "apply_edits");
        await ConnectAsync(second, "apply_edits");
        var requestId = Guid.NewGuid();
        McpToolCall Call(McpRegistration registration) => new("local", "apply_edits", JsonSerializer.SerializeToElement(new
        {
            projectId = registration.Windows.Single().ProjectId, requestId
        }));
        var result = await broker.CallToolAsync(Call(first), Token);
        Assert.Equal(first.InstanceId, result.Data.GetProperty("instanceId").GetGuid());
        var conflict = await Assert.ThrowsAsync<McpOperationException>(() => broker.CallToolAsync(Call(second), Token));
        Assert.Equal("request_conflict", conflict.Code);
    }
}
