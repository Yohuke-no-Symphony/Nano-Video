using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export.Tests;

public sealed class VersionCommandLineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-version-cli-");

    [Fact]
    public async Task NestedConflictRequiresExplicitTopLevelVersionAndDoesNotBlockTheSource()
    {
        var file = Create();
        var source = file.Document.Timelines.Single();
        var variant = await CompositionVariants.CreateAsync(file, source.Id, "Vertical");
        var childId = variant.TimelineId;
        var childVersion = new ProjectVersions(file with { Document = variant }).ValidVersion();
        Assert.NotNull(childVersion);
        var child = new Clip(Guid.NewGuid(), "Nested", ClipKind.Composition, 0, .5) { CompositionId = childId };
        var mixed = TimelineFiles.Create(variant, "Mix") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [child] }] }
        };
        var top = ProjectStore.Persist(file with { Document = mixed });
        var versions = new ProjectVersions(top);
        Assert.Null(versions.ValidVersion());
        var saved = await versions.SaveAsync(ProjectVersions.OutputReference(mixed.TimelineId));
        var changed = top.Document.Timelines.Select(t => t.Id == childId ? WithText(t, "Here") :
            t.Id == source.Id ? WithText(t, "Upstream") : t).ToArray();
        var conflicting = ProjectStore.Persist(top with { Document = top.Document with { Timelines = changed } });
        var current = new ProjectVersions(conflicting);
        var before = current.References().OrderBy(e => e.Key, StringComparer.Ordinal).ToArray();
        var issue = Assert.Single(await current.ConflictsAsync());
        Assert.Equal(childId, issue.VariantId);
        Assert.False(issue.CanApply);
        Assert.Equal(saved.Id, current.ValidVersion());
        var output = Path.Combine(root.FullName, "mix.mp4");
        var error = await RunAsync(1, conflicting.Path, output);
        Assert.Contains("--version", error);
        Assert.False(File.Exists(output));
        var wrong = await RunAsync(1, conflicting.Path, output, "--version", childVersion);
        Assert.Contains(childVersion, wrong);
        Assert.False(File.Exists(output));
        await RunAsync(0, conflicting.Path, output, "--version", saved.Id);
        Assert.True(new FileInfo(output).Length > 0);
        var sourcePath = Path.Combine(file.DirectoryPath, source.Path);
        var sourceOutput = Path.Combine(root.FullName, "source.mp4");
        await RunAsync(0, sourcePath, sourceOutput);
        Assert.True(new FileInfo(sourceOutput).Length > 0);
        Assert.Equal(before, current.References().OrderBy(e => e.Key, StringComparer.Ordinal));
        Assert.Empty(Directory.GetDirectories(Path.Combine(file.DirectoryPath, "versions", "queue")));
    }

    [Fact]
    public async Task ExportAppliesACompatibleSourceChangeInMemoryWithoutRewritingEitherVariant()
    {
        var file = Create();
        var source = file.Document.Timelines.Single();
        var child = await CompositionVariants.CreateAsync(file, source.Id, "Child");
        var nested = await CompositionVariants.CreateAsync(file with { Document = child }, child.TimelineId, "Nested");
        var track = source.Sequence.Tracks.Single();
        var longer = track.Clips.Single() with { Duration = 1 };
        var updated = source with { Sequence = source.Sequence with { Tracks = [track with { Clips = [longer] }] } };
        var stored = ProjectStore.Persist(file with
        {
            Document = nested with { Timelines = nested.Timelines.Select(t => t.Id == source.Id ? updated : t).ToArray() }
        });
        var versions = new ProjectVersions(stored);
        var before = versions.References().OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        var output = Path.Combine(root.FullName, "refreshed.mp4");
        await RunAsync(0, stored.Path, output);
        using var result = await ExportTools.ProbeAsync(output);
        Assert.Equal("24", result.RootElement.GetProperty("streams")[0].GetProperty("nb_frames").GetString());
        var disk = ProjectStore.Open(stored.Path).Document;
        Assert.All(disk.Timelines.Where(t => t.Variant is not null),
            t => Assert.Equal(.5, t.Sequence.Tracks.Single().Clips.Single().Duration.TotalSeconds));
        Assert.Equal(before, versions.References().OrderBy(item => item.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task ScriptedVersionsRequireExplicitTrustAndNeverExportABrokenBuild()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public static class Helper { }", [])
        {
            Path = "Assets/Helper.cs"
        };
        var file = Create(script);
        var versions = new ProjectVersions(file);
        var good = await versions.SaveAsync("accepted");
        var bad = new ProjectVersions(file with
        {
            Document = file.Document with { Scripts = [script with { Source = "public class Helper { int value = ; }" }] }
        });
        var broken = await bad.SaveAsync("broken");
        var output = Path.Combine(root.FullName, "result.mp4");
        await RunAsync(1, file.Path, output, "--version", good.Id);
        Assert.False(File.Exists(output));
        var error = await RunAsync(1, file.Path, output, "--version", broken.Id, "--trust-code");
        Assert.Contains("CS", error);
        Assert.False(File.Exists(output));
        await RunAsync(0, file.Path, output, "--trust-code", "--version", good.Id);
        var bytes = File.ReadAllBytes(output);
        Assert.NotEmpty(bytes);
        await RunAsync(1, file.Path, output, "--version", good.Id, "--trust-code");
        Assert.Equal(bytes, File.ReadAllBytes(output));
        var dependency = good.Dependencies.Single(item => item.Kind == "Script");
        File.WriteAllText(Path.Combine(file.DirectoryPath, "versions", "objects", dependency.Hash + ".blob"), "damaged");
        var rejected = Path.Combine(root.FullName, "damaged.mp4");
        await RunAsync(1, file.Path, rejected, "--version", good.Id, "--trust-code");
        Assert.False(File.Exists(rejected));
        Assert.Empty(Directory.GetDirectories(Path.Combine(file.DirectoryPath, "versions", "queue")));
    }

    [Fact]
    public async Task IncompleteDuplicateOrUnknownExportOptionsFailWithUsageInsteadOfLaunchingTheStudio()
    {
        foreach (var args in new string[][]
        {
            [], ["project", "file.mp4", "--version"], ["project", "file.mp4", "--version", "--trust-code"],
            ["project", "file.mp4", "--version", "x", "--version", "y"],
            ["project", "file.mp4", "--trust-code", "--trust-code"], ["project", "file.mp4", "--yes"]
        })
        {
            var message = await RunAsync(2, args);
            Assert.Contains("--export", message);
            Assert.Contains("--version", message);
        }
    }

    private ProjectFile Create(params ScriptAsset[] scripts)
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, .5) { Text = new("Original") };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [title] };
        return ProjectCreationService.Create(root.FullName, new ProjectDocument("Show", 160, 90, new(24))
        {
            Sequence = new() { Tracks = [track] },
            Scripts = scripts,
            Export = new(EncodeMode: HardwareMode.Cpu)
        });
    }

    private static TimelineDocument WithText(TimelineDocument timeline, string text)
    {
        var track = timeline.Sequence.Tracks.Single();
        var clip = track.Clips.Single();
        return timeline with
        {
            Sequence = timeline.Sequence with { Tracks = [track with { Clips = [clip with { Text = new(text) }] }] }
        };
    }

    private async Task<string> RunAsync(int expected, params string[] args)
    {
        var name = OperatingSystem.IsWindows() ? "NanoVideo.Desktop.exe" : "NanoVideo.Desktop";
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, name))
        {
            WorkingDirectory = root.FullName,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            ArgumentList = { "--export" }
        };
        foreach (var value in args)
        {
            start.ArgumentList.Add(value);
        }
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
        var diagnostics = await errors;
        Assert.True(process.ExitCode == expected, $"Exit {process.ExitCode}, expected {expected}. {diagnostics}");
        return diagnostics;
    }

    public void Dispose() => root.Delete(true);
}
