using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ModelContextProtocol.Client;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Mcp.Protocol;
using NanoVideo.Desktop.Playback;

namespace NanoVideo.Desktop.Ui.Tests;

internal sealed partial class PublishedMcpProbe
{
    internal const string REQUIREMENTS = "Preserve manual keys. Render the project canvas.";
    private readonly List<string> events = [];
    private readonly string root;
    private readonly string evidence;
    private readonly CancellationToken token;
    private readonly PublishedMcpSignals signals;
    private McpClient client = null!;

    private PublishedMcpProbe(string root, string evidence, CancellationToken token)
    {
        this.root = root;
        this.evidence = evidence;
        this.token = token;
        signals = new(root, token);
    }

    private static async Task<int> Main(string[] args)
    {
        if (args.Length is not (2 or 4) || !File.Exists(args[0]) ||
            args.Length == 4 && (args[2] != "--codex" || !File.Exists(args[3]) || !OperatingSystem.IsMacOS()))
        {
            Console.Error.WriteLine("Usage: PublishedMcpProbe <desktop-executable> <evidence-directory> [--codex <macOS-executable>]");
            return 2;
        }
        var folder = Directory.CreateTempSubdirectory("nv-published-mcp-");
        var output = Directory.CreateDirectory(args[1]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var probe = new PublishedMcpProbe(folder.FullName, output.FullName, timeout.Token);
        try
        {
            await probe.RunAsync(Path.GetFullPath(args[0]), args.Length == 4 ? Path.GetFullPath(args[3]) : null);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            foreach (var name in new[] { "registration", "connected", "missing-media", "manual-key", "focused-b", "quarter-preview", "returned" })
            {
                var image = Path.Combine(folder.FullName, name + ".png");
                if (File.Exists(image))
                {
                    File.Copy(image, Path.Combine(output.FullName, name + ".png"), true);
                }
            }
            folder.Delete(true);
        }
    }

    private void Record(string step)
    {
        events.Add(step);
        Console.WriteLine(step);
        File.WriteAllLines(Path.Combine(evidence, "steps.txt"), events);
    }

    private async Task RunAsync(string executable, string? codex)
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        var profile = new McpProfile(Path.Combine(root, "Profile"));
        var settings = new McpPreferences(port);
        await McpSettingsFile.WriteAsync(profile, settings, token);
        var claude = Directory.CreateDirectory(Path.Combine(root, "Claude"));
        if (codex is not null)
        {
            await SetupCodexAsync();
        }
        Environment.SetEnvironmentVariable(UserDataDirectory.VARIABLE, profile.PreferencesDirectory);
        var projects = await CreateProjectsAsync();
        var dll = executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(dll ? "dotnet" : executable)
        {
            UseShellExecute = false, WorkingDirectory = root
        };
        if (dll)
        {
            start.ArgumentList.Add(executable);
        }
        start.Environment["NANOVIDEO_MCP_PROBE"] = root;
        start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(PublishedMcpProbe).Assembly.Location;
        start.Environment[UserDataDirectory.VARIABLE] = profile.PreferencesDirectory;
        start.Environment["CLAUDE_CONFIG_DIR"] = claude.FullName;
        start.Environment["CODEX_HOME"] = Path.Combine(root, "Codex");
        start.Environment["DSH_HOME"] = Path.Combine(root, "DeepSeek");
        start.Environment["HOME"] = Directory.CreateDirectory(Path.Combine(root, "Home")).FullName;
        using var desktop = Process.Start(start) ?? throw new IOException(executable);
        try
        {
            Record($"Started {Path.GetFileName(executable)} in an isolated profile");
            var ready = signals.AwaitAsync("registered");
            if (await Task.WhenAny(ready, desktop.WaitForExitAsync(token)) != ready)
            {
                throw new InvalidOperationException($"Desktop stopped before registration ({desktop.ExitCode}).");
            }
            await ready;
            using var config = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(claude.FullName, ".claude.json"), token));
            var server = config.RootElement.GetProperty("mcpServers").GetProperty("nanovideo");
            var authorization = server.GetProperty("headers").GetProperty("Authorization").GetString()!;
            var endpoint = new Uri(server.GetProperty("url").GetString()!);
            Assert.Equal(settings.Endpoint, endpoint.AbsoluteUri);
            Assert.Contains(Directory.EnumerateFiles(claude.FullName, "SKILL.md", SearchOption.AllDirectories),
                file => file.Contains("nanovideo-mcp", StringComparison.Ordinal));
            Record("Native preferences saved, temporary Claude Code configuration and bundled Skill installed");
            if (codex is not null)
            {
                await VerifyCodexAsync(codex, endpoint);
            }
            var transport = new HttpClientTransport(new()
            {
                Endpoint = endpoint, TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = authorization }
            });
            await using (client = await McpClient.CreateAsync(transport, new() { ProtocolVersion = "2026-07-28" },
                cancellationToken: token))
            {
                var tools = await client.ListToolsAsync(cancellationToken: token);
                Assert.Contains(tools, tool => tool.Name == "list_component_types");
                Assert.Equal(48, tools.Count);
                Assert.Contains(tools, tool => tool.Name == "get_timeline_blackboard");
                Assert.Equal(REQUIREMENTS, (await Call("get_creation_requirements")).GetProperty("creationRequirements").GetString());
                var initial = await Call("list_projects");
                var instance = Assert.Single(initial.GetProperty("instances").EnumerateArray());
                Assert.Equal(desktop.Id, instance.GetProperty("processId").GetInt32());
                Assert.Empty(initial.GetProperty("projects").EnumerateArray());
                var welcome = Assert.Single(instance.GetProperty("windows").EnumerateArray());
                Record($"SDK discovered {tools.Count} tools, instance {GuidOf(instance, "instanceId")}, welcome {GuidOf(welcome, "windowId")}");
                await WorkflowAsync(GuidOf(instance, "instanceId"), projects.A, projects.B);
            }
            signals.Complete("verify-welcome");
            await signals.AwaitAsync("revoked");
            using var http = new HttpClient();
            http.DefaultRequestHeaders.Add("Authorization", authorization);
            using var denied = await http.GetAsync(endpoint, token);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            signals.Complete("exit");
            await desktop.WaitForExitAsync(token);
            Assert.Equal(0, desktop.ExitCode);
            Assert.Equal("Quarter", JsonFile.Read<UserSettings>(Path.Combine(profile.PreferencesDirectory, "settings.json")).PreviewQuality);
            for (var i = 0; ; i++)
            {
                try
                {
                    using var check = new TcpListener(IPAddress.Loopback, port);
                    check.Start();
                    break;
                }
                catch (SocketException) when (i < 80)
                {
                    await Task.Delay(100, token);
                }
            }
            Record("Only one welcome window remained. Revocation returned 401. Explicit exit released the listener.");
        }
        finally
        {
            if (!desktop.HasExited)
            {
                desktop.Kill(entireProcessTree: true);
                await desktop.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private async Task<(ProjectFile A, ProjectFile B)> CreateProjectsAsync()
    {
        // A static background would have no scalable decode pass. Use a real video to observe 1/4 playback.
        var source = ProjectCreationService.Create(root, new ProjectDocument("Source", 1920, 1080, new(30))
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Source", TrackKind.Standard)
                {
                    Clips = [new(Guid.NewGuid(), "Blue", ClipKind.Shape, 0, 2)
                    {
                        Box = new(1920, 1080), Shape = new() { Fill = 0xFF15365B, GradientEnd = 0xFF296087 }
                    }]
                }]
            },
            Export = new(EncodeMode: HardwareMode.Cpu)
        });
        await VideoExport.RunAsync(source, Path.Combine(root, "replacement.mp4"), token);
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/missing.mp4");
        var originals = new[] { "A", "B" }.Select((text, index) => new Clip(Guid.NewGuid(), text, ClipKind.Text, index, 1)
        {
            Text = new(text) { FontSize = 124 }, Box = new(1600, 400)
        }).ToArray();
        var a = ProjectCreationService.Create(root, new ProjectDocument("A", 1920, 1080, new(30))
        {
            Assets = [video],
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "Titles", TrackKind.Standard) { Clips = originals },
                    new(Guid.NewGuid(), "Backdrop", TrackKind.Standard)
                    {
                        Clips = [new(Guid.NewGuid(), "Picture", ClipKind.Video, 0, 2)
                        {
                            AssetId = video.Id, Box = new(1920, 1080), IncludeAudio = false
                        }]
                    }
                ]
            }
        });
        return (a, ProjectCreationService.Create(root, ProjectDocument.CreateDefault("B")));
    }
}
