using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Ui.Tests;

internal sealed class McpStudioFixture : IAsyncDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-tools-");
    private readonly DesktopStartupCoordinator startup;
    private McpClient? client;
    private McpProfile? profile;

    public McpStudioFixture(ProjectDocument? project = null, ProjectFile? existing = null, bool trustFixture = false)
    {
        var dir = root.CreateSubdirectory("Project");
        Host = new StudioHost(root.CreateSubdirectory("Settings").FullName);
        startup = new(Host, _ => { }, () => { });
        Automation = new(Host, startup, connect: false);
        Studio = new(App.CreateMainWindow(), Host);
        var file = existing ?? ProjectStore.Persist(TimelineFiles.Prepare(FixtureMedia.Stage(
            new ProjectFile(Path.Combine(dir.FullName, "Studio.nvproj"), project ?? ProjectDocument.CreateDefault("Studio")))));
        if (trustFixture)
        {
            var trust = new ScriptTrust();
            trust.Open(Host.DirectoryPath, file.Path);
            trust.Grant(true);
        }
        var compiled = file.Document.Scripts.Length > 0
            ? ScriptVersion.Compile(file.Document.Scripts, TestContext.Current.CancellationToken, file.Document.Resources) : null;
        Studio.Attach(file, compiled);
        Studio.Window.Show();
    }

    public string Root => root.FullName;
    public StudioHost Host { get; }
    public StudioController Studio { get; }
    public McpDesktopAutomation Automation { get; private set; }
    public object Scope => new { kind = "timeline", timelineId = Studio.Document.TimelineId };

    public async Task ConnectClientAsync()
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        var settings = new McpPreferences(McpSdkConnection.FreePort(), "Preserve both neighboring works.");
        profile = new McpProfile(Host.DirectoryPath);
        await McpSettingsFile.WriteAsync(profile, settings, deadline.Token);
        await Automation.DisposeAsync();
        Automation = new McpDesktopAutomation(Host, startup);
        await McpSdkConnection.ReadyAsync(Automation, deadline.Token);
        var registration = new McpHarnessRegistration(Automation, profile);
        var harness = TestMcpSettingsService.Discover(Root).Single(row => row.Id == "claude");
        var session = await McpSdkConnection.RegisterAsync(registration, harness, settings, deadline.Token);
        client = session.Client;
        var requirements = await InvokeAsync(new("local-test", "get_creation_requirements", JsonSerializer.SerializeToElement(new { })));
        Assert.Equal(settings.CreationRequirements, requirements.GetProperty("creationRequirements").GetString());
        var listing = await InvokeAsync(new("local-test", "list_projects", JsonSerializer.SerializeToElement(new { })));
        Assert.Equal(Host.Sessions.Select(s => s.ProjectId).Order(),
            listing.GetProperty("projects").EnumerateArray().Select(item => item.GetProperty("projectId").GetGuid()).Order());
    }

    public McpToolCall Request(string tool, object values)
    {
        var args = JsonSerializer.SerializeToNode(values, JsonSerializerOptions.Web)!.AsObject();
        args.TryAdd("projectId", JsonValue.Create(Studio.ProjectId));
        if (!Automation.Definitions.Single(def => def.Name == tool).ReadOnly)
        {
            args.TryAdd("requestId", JsonValue.Create(Guid.NewGuid()));
            args.TryAdd("expectedRevision", JsonValue.Create(Studio.Revision));
        }
        return new("local-test", tool, JsonSerializer.SerializeToElement(args));
    }

    public Task<JsonElement> InvokeAsync(string tool, object values) => InvokeAsync(Request(tool, values));

    private async Task<JsonElement> InvokeAsync(McpToolCall request)
    {
        if (client is null)
        {
            return (await Automation.InvokeAsync(request)).Data;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var args = request.Arguments.Deserialize<Dictionary<string, object?>>(McpJson.Options)!;
        var response = await client.CallToolAsync(request.Name, args, cancellationToken: deadline.Token);
        Assert.NotNull(response.StructuredContent);
        var payload = response.StructuredContent.Value;
        if (response.IsError == true)
        {
            var error = payload.Deserialize<McpError>(McpJson.Options)!;
            throw new McpFailure(error.Code, error.Message, error.Details);
        }
        return payload;
    }

    public Task<JsonElement> ApplyAsync(object[] operations, object? scope = null, bool dryRun = false) =>
        InvokeAsync("apply_edits", new { scope = scope ?? Scope, operations, dryRun });

    public async Task<JsonElement> JobAsync(string tool, object values, string? failure = null)
    {
        var request = Request(tool, values);
        var reply = await InvokeAsync(request);
        var jobId = reply.GetProperty("jobId").GetGuid();
        Assert.Equal(jobId, (await InvokeAsync(request)).GetProperty("jobId").GetGuid());
        var result = await WaitJobAsync(jobId);
        if (failure is null)
        {
            Assert.True(result.GetProperty("state").GetString() == "succeeded", result.GetRawText());
            return result.GetProperty("result");
        }
        Assert.True(result.TryGetProperty("error", out var error), result.GetRawText());
        Assert.Equal(failure, error.GetProperty("code").GetString());
        return error;
    }

    public async Task<JsonElement> WaitJobAsync(Guid jobId)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        while (true)
        {
            var job = await InvokeAsync("get_job", new { jobId });
            if (job.GetProperty("state").GetString() is "succeeded" or "failed" or "cancelled")
            {
                return job;
            }
            await Task.Delay(10, deadline.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (client is not null)
        {
            await client.DisposeAsync();
        }
        await Automation.DisposeAsync();
        foreach (var studio in Host.Sessions)
        {
            await studio.RequestCloseAsync(UnsavedPolicy.Discard);
        }
        startup.Welcome?.Close();
        if (profile is not null)
        {
            await McpSdkConnection.WaitForShutdownAsync(profile, TestContext.Current.CancellationToken);
        }
        root.Delete(true);
    }
}
