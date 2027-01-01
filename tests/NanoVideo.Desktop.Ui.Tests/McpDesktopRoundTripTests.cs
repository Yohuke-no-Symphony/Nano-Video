using System.Net;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using ModelContextProtocol.Client;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Mcp.Protocol;
using static NanoVideo.Desktop.Ui.Tests.McpSdkConnection;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpDesktopRoundTripTests
{
    [AvaloniaFact]
    public async Task SdkClientEditsTwoTitlesThroughSharedBrokerThenUndoesRedoesSavesAndReopens()
    {
        var settings = new McpPreferences(FreePort(), "Use two titles.");
        var folder = Directory.CreateTempSubdirectory("nv-desktop-sdk-");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(75));
        var token = deadline.Token;
        var profile = new McpProfile(folder.CreateSubdirectory("Preferences").FullName);
        var first = new StudioHost(profile.PreferencesDirectory);
        var second = new StudioHost(profile.PreferencesDirectory);
        var owner = new DesktopStartupCoordinator(first, _ => { }, () => { });
        var other = new DesktopStartupCoordinator(second, _ => { }, () => { });
        try
        {
            await McpSettingsFile.WriteAsync(profile, settings, token);
            await owner.StartAsync(null);
            await other.StartAsync(null);
            await using var api = new McpDesktopAutomation(first, owner);
            await using var peer = new McpDesktopAutomation(second, other);
            await Task.WhenAll(ReadyAsync(api, token), ReadyAsync(peer, token));
            var registration = new McpHarnessRegistration(api, profile);
            var harness = TestMcpSettingsService.Discover(folder.FullName).Single(row => row.Id == "claude");
            var (connected, address, authorization) = await RegisterAsync(registration, harness, settings, token);
            await using (var client = connected)
            {
                var tools = await client.ListToolsAsync(cancellationToken: token);
                var expected = api.Definitions.Select(tool => tool.Name).Append("get_creation_requirements").Append("list_projects");
                Assert.Equal(expected.Order(), tools.Select(tool => tool.Name).Order());
                Assert.Equal(48, tools.Count);
                Assert.Contains(tools, tool => tool.Name == "get_timeline_blackboard");
                Assert.DoesNotContain(tools, tool => tool.Name == "collect_media");
                Assert.Contains(tools, tool => tool.Name == "list_component_types");
                Assert.Contains(tools, tool => tool.Name == "read_asset");
                Assert.Contains(tools, tool => tool.Name == "ping_asset");
                Assert.False(Assert.Single((await peer.GetStatusAsync(token)).Clients).HasConnected);

                async Task<JsonElement> Call(string name, object? values = null)
                {
                    var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(
                        JsonSerializer.Serialize(values ?? new { }, McpJson.Options));
                    var result = await client.CallToolAsync(name, args, cancellationToken: token);
                    Assert.False(result.IsError == true, result.StructuredContent?.GetRawText());
                    Assert.NotNull(result.StructuredContent);
                    return result.StructuredContent.Value;
                }

                var requirements = await Call("get_creation_requirements");
                Assert.Equal(settings.CreationRequirements, requirements.GetProperty("creationRequirements").GetString());
                var initial = await Call("list_projects");
                Assert.Equal(2, initial.GetProperty("instances").GetArrayLength());
                Assert.Empty(initial.GetProperty("projects").EnumerateArray());
                Assert.True(Assert.Single((await peer.GetStatusAsync(token)).Clients).HasConnected);
                var welcome = Assert.Single(api.GetRegistration().Windows);
                var created = await Call("project_create", new
                {
                    first.InstanceId, welcome.WindowId, mode = "current", parentDirectory = folder.FullName, name = "SDK",
                    requestId = Guid.NewGuid()
                });
                var studio = Assert.Single(first.Sessions);
                var projectId = created.GetProperty("projectId").GetGuid();
                var timelineId = created.GetProperty("timelineId").GetGuid();
                var path = created.GetProperty("path").GetString()!;
                Assert.Equal(studio.ProjectId, projectId);
                Assert.Empty(second.Sessions);
                var board = await Call("get_timeline_blackboard", new { projectId, timelineId });
                Assert.Empty(board.GetProperty("variables").EnumerateArray());
                var scope = new { kind = "timeline", timelineId };
                var inserted = await Call("apply_edits", new
                {
                    projectId, requestId = Guid.NewGuid(), scope, expectedRevision = created.GetProperty("revision").GetInt64(),
                    operations = new object[]
                    {
                        new { op = "track_add", name = "Titles", tempId = "row" },
                        new { op = "clip_insert", trackId = "row", tempId = "a", kind = "text", text = "A",
                            start = new { frame = 0 }, duration = new { frame = 6 } },
                        new { op = "clip_insert", trackId = "row", tempId = "b", kind = "text", text = "B",
                            start = new { frame = 6 }, duration = new { frame = 6 } }
                    }
                });
                var font = Assert.Single(studio.Document.Resources, resource => resource.Id == DefaultFonts.SansId);
                Assert.True(File.Exists(AssetDisk.Resolve(studio.File!.DirectoryPath, font.Path) + ".meta"));
                var ids = inserted.GetProperty("tempIds");
                var request = new
                {
                    projectId, scope, expectedRevision = inserted.GetProperty("revision").GetInt64(), requestId = Guid.NewGuid(),
                    operations = new[]
                    {
                        new { op = "text_set", clipId = ids.GetProperty("a").GetGuid(), text = "Opening" },
                        new { op = "text_set", clipId = ids.GetProperty("b").GetGuid(), text = "Ending" }
                    }
                };
                var edited = await Call("apply_edits", request);
                Assert.True(JsonElement.DeepEquals(edited, await Call("apply_edits", request)));
                Assert.Equal(["Opening", "Ending"], Texts(studio));
                var editId = edited.GetProperty("editId").GetGuid();
                var undone = await Call("undo", new
                {
                    projectId, scope, expectedRevision = edited.GetProperty("revision").GetInt64(),
                    expectedEditId = editId, requestId = Guid.NewGuid()
                });
                Assert.Equal(["A", "B"], Texts(studio));
                var redone = await Call("redo", new
                {
                    projectId, scope, expectedRevision = undone.GetProperty("revision").GetInt64(),
                    expectedEditId = undone.GetProperty("redo").GetProperty("editId").GetGuid(), requestId = Guid.NewGuid()
                });
                Assert.Equal(["Opening", "Ending"], Texts(studio));
                var expectedRevision = redone.GetProperty("revision").GetInt64();
                await Call("project_save", new { projectId, expectedRevision, requestId = Guid.NewGuid() });
                Assert.False(studio.Modified);
                Assert.DoesNotContain(settings.CreationRequirements, File.ReadAllText(path));
                Assert.Equal("Opening", ProjectStore.Open(path).Document.Sequence.Tracks[0].Clips[0].Text!.Content);
                var close = new { projectId, expectedRevision, requestId = Guid.NewGuid() };
                var closed = await Call("project_close", close);
                Assert.True(JsonElement.DeepEquals(closed, await Call("project_close", close)));
                Assert.Empty(first.Sessions);
                var reopened = await Call("project_open", new
                {
                    first.InstanceId, windowId = closed.GetProperty("welcomeWindowId").GetGuid(), mode = "current", path,
                    requestId = Guid.NewGuid()
                });
                Assert.NotEqual(projectId, reopened.GetProperty("projectId").GetGuid());
                Assert.Equal(["Opening", "Ending"], Texts(Assert.Single(first.Sessions)));
                Assert.Empty(second.Sessions);
                async Task<JsonElement> Output(string name, string outputPath)
                {
                    var project = Assert.Single(first.Sessions);
                    var parameters = new Dictionary<string, object?>
                    {
                        ["projectId"] = project.ProjectId, ["timelineId"] = timelineId,
                        ["requestId"] = Guid.NewGuid(), ["expectedRevision"] = project.Revision, ["outputPath"] = outputPath
                    };
                    if (name == "render_frame")
                    {
                        parameters["frame"] = 6;
                    }
                    else
                    {
                        parameters["options"] = new { encodeMode = "cpu" };
                    }
                    var queued = await Call(name, parameters);
                    var jobId = queued.GetProperty("jobId").GetGuid();
                    Assert.Equal(jobId, (await Call(name, parameters)).GetProperty("jobId").GetGuid());
                    while (true)
                    {
                        var job = await Call("get_job", new { jobId, first.InstanceId });
                        var state = job.GetProperty("state").GetString();
                        if (state is "queued" or "running" or "committing")
                        {
                            await Task.Delay(45, token);
                            continue;
                        }
                        Assert.True(state == "succeeded", job.GetRawText());
                        var data = job.GetProperty("result");
                        Assert.Equal(jobId, data.GetProperty("jobId").GetGuid());
                        Assert.True(data.GetProperty("verified").GetBoolean());
                        Assert.Equal(outputPath, data.GetProperty("outputPath").GetString());
                        Assert.Equal(new FileInfo(outputPath).Length, data.GetProperty("bytes").GetInt64());
                        return data;
                    }
                }
                var frame = await Output("render_frame", Path.Combine(folder.FullName, "Ending.png"));
                var video = await Output("export_video", Path.Combine(folder.FullName, "Two titles.mp4"));
                Assert.Equal(6, frame.GetProperty("frame").GetInt32());
                Assert.Equal(12L, video.GetProperty("frameCount").GetInt64());
                Assert.Equal(1920, video.GetProperty("width").GetInt32());
                Assert.Equal(1080, frame.GetProperty("height").GetInt32());
            }
            await registration.RevokeAsync(harness, token);
            using var http = new HttpClient();
            http.DefaultRequestHeaders.Add("Authorization", authorization);
            using var revoked = await http.GetAsync(address, token);
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        }
        finally
        {
            foreach (var session in first.Sessions.Concat(second.Sessions))
            {
                await session.RequestCloseAsync(UnsavedPolicy.Discard);
            }
            owner.Welcome?.Close();
            other.Welcome?.Close();
            await WaitForShutdownAsync(profile, TestContext.Current.CancellationToken);
            folder.Delete(true);
        }
    }

    private static IEnumerable<string> Texts(StudioController studio) =>
        studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.Text!.Content);
}
