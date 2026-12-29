using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Avalonia.Threading;
using NanoVideo.Desktop.Startup;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    private readonly Task connectionLoop;
    private McpPipeConnection? connection;

    internal McpRegistration GetRegistration()
    {
        var windows = host.Sessions.Select(studio => new McpWindow(studio.WindowId, studio.ProjectId,
            studio.Document.Name, studio.File!.Path, studio.Revision, studio.Document.TimelineId, studio.Modified,
            studio.HasDraft, studio.Closing, studio.HasPendingRefresh)).ToList();
        if (startup.Welcome is { IsVisible: true, DataContext: WelcomeViewModel welcome })
        {
            windows.Add(new(welcome.WindowId, null, null, null, 0, null, false, false, false, false));
        }
        return new(McpProfile.PIPE_VERSION, host.InstanceId, Environment.ProcessId, windows);
    }

    private void OnSessionsChanged()
    {
        if (Volatile.Read(ref connection) is { } pipe)
        {
            _ = PublishRegistrationAsync(pipe, GetRegistration());
        }
    }

    private async Task ConnectAsync()
    {
        var token = lifetime.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var client = await TryConnectAsync(120, token).ConfigureAwait(false);
                if (client is null)
                {
                    StartBroker();
                    client = await TryConnectAsync(2500, token).ConfigureAwait(false);
                }
                if (client is not null)
                {
                    await using var pipe = new McpPipeConnection(client, OnRequestAsync);
                    using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
                    handshake.CancelAfter(TimeSpan.FromSeconds(5));
                    var registration = await Dispatcher.UIThread.InvokeAsync(GetRegistration, DispatcherPriority.Background, handshake.Token);
                    await pipe.CallAsync<bool>("hello", new McpDesktopHello(registration, Definitions), handshake.Token).ConfigureAwait(false);
                    Volatile.Write(ref connection, pipe);
                    try
                    {
                        await pipe.Completion.WaitAsync(token).ConfigureAwait(false);
                    }
                    finally
                    {
                        Volatile.Write(ref connection, null);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or McpOperationException or
                                          InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
            {
                Trace.TraceWarning("NanoVideo MCP: {0}", error.Message);
            }
            await Task.Delay(500, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<NamedPipeClientStream?> TryConnectAsync(int timeoutMilliseconds, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", profile.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeoutMilliseconds, token).ConfigureAwait(false);
            return pipe;
        }
        catch (TimeoutException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private void StartBroker()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "mcp", OperatingSystem.IsWindows() ? "NanoVideo.Mcp.exe" : "NanoVideo.Mcp");
        if (!File.Exists(executable))
        {
            return;
        }
        profile.EnsurePrivateDirectory();
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--preferences-directory");
        start.ArgumentList.Add(profile.PreferencesDirectory);
        using var process = Process.Start(start);
    }

    public Task<McpServiceStatus> GetStatusAsync(CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("get_status", cancellationToken: token);

    public Task<McpServiceStatus> SaveSettingsAsync(McpPreferencesChange preferences, CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("save_settings", preferences, token);

    public Task<McpServiceStatus> RegisterClientAsync(McpClientCredential credential, CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("register_client", credential, token);

    public Task<McpServiceStatus> RevokeClientAsync(string clientId, CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("revoke_client", clientId, token);

    private McpPipeConnection GetConnection() => Volatile.Read(ref connection) ??
        throw new McpOperationException("service_unavailable", "The local MCP service is unavailable.");

    private async Task<object?> OnRequestAsync(McpPipeConnection pipe, string method, JsonElement data, CancellationToken token)
    {
        switch (method)
        {
            case "get_registration":
                return await Dispatcher.UIThread.InvokeAsync(GetRegistration, DispatcherPriority.Background, token);
            case "call_tool":
                var call = data.Deserialize<McpToolCall>(McpJson.Options) ??
                    throw new McpOperationException("invalid_arguments", "The local MCP tool call was invalid.");
                var dispatched = await Dispatcher.UIThread.InvokeAsync<Task<McpToolResult>>(() => InvokeAsync(call, token),
                    DispatcherPriority.Normal, token);
                return await dispatched.ConfigureAwait(false);
            default:
                throw new McpOperationException("unknown_method", "Unknown local MCP method.");
        }
    }

    private async Task PublishRegistrationAsync(McpPipeConnection pipe, McpRegistration registration)
    {
        try
        {
            await pipe.CallAsync<bool>("update_registration", registration, lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or McpOperationException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

}
