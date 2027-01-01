using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Export.Worker;

namespace NanoVideo.Export.Tests;

public sealed class WorkerProtocolTests
{
    [Fact]
    public void WorkerRestoresOnlyVerifiedJobFontsAndFailsIfTheSnapshotChanges()
    {
        var directory = Directory.CreateTempSubdirectory("nv-font-snapshot-");
        try
        {
            var projectPath = Path.Combine(directory.FullName, "Fonts.nvproj");
            var font = new ProjectResource(Guid.NewGuid(), "Assets/Nested/Font.ttc");
            var file = TimelineFiles.Prepare(new(projectPath, ProjectDocument.CreateDefault("Fonts") with
            {
                Resources = [font]
            }));
            var staged = Path.Combine(directory.FullName, $"{font.Id:N}.font");
            byte[] bytes = [0, 1, 2, 3];
            File.WriteAllBytes(staged, bytes);
            var request = new ExportRequest(ExportRequest.PROTOCOL_VERSION, Guid.NewGuid(), projectPath,
                file.Document, null, Path.Combine(directory.FullName, "out.mp4"), false)
            {
                FontHashes = new() { [font.Id] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) }
            };
            var worker = JsonSerializer.Deserialize<ExportRequest>(JsonSerializer.Serialize(request))!;
            var frozen = Assert.Single(worker.Restore().Resources);
            Assert.Equal(staged, frozen.FrozenPath);
            Assert.Null(font.FrozenPath);
            Assert.DoesNotContain(staged, JsonSerializer.Serialize(frozen));
            File.WriteAllBytes(staged, [1, 2, 3, 4]);
            Assert.Throws<InvalidDataException>(() => worker.Restore());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void RejectsLegacyScalarWorkerAndProjectSnapshots()
    {
        var project = ProjectDocument.CreateDefault("Vector");
        var request = new ExportRequest(1, Guid.NewGuid(), Path.GetFullPath("sample.nvproj"),
            project, null, Path.GetFullPath("sample.mp4"), false);
        Assert.Throws<InvalidDataException>(() => request.Restore());
        var old = request with { Version = ExportRequest.PROTOCOL_VERSION, Snapshot = project with { FormatVersion = 2 } };
        Assert.Throws<InvalidDataException>(() => old.Restore());
    }

    [Fact]
    public async Task ScriptLogsRemainOrderedUntilSingleTerminalEvent()
    {
        var job = Guid.NewGuid();
        var log = new ScriptLog("Warning", "检查参数", "Assets/Light.cs", 22, 9, "Light.Evaluate", Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), 14, Guid.NewGuid(), Guid.NewGuid());
        var events = new ExportEvent[]
        {
            new(job, ExportEventKind.ScriptLog, Log: log), new(job, ExportEventKind.Progress, .5),
            new(job, ExportEventKind.ScriptLog, Log: log with { FrameIndex = 15 }),
            new(job, ExportEventKind.Completed, 1, Bytes: 20)
        };
        var updates = new List<ExportEvent>();
        using var input = new StringReader(string.Join("\n", events.Select(item => JsonSerializer.Serialize(item))));
        var result = await ExportClient.ReceiveAsync(input, job, updates.Add, default);
        Assert.Equal(events[..^1], updates);
        Assert.Equal(events[^1], result);
    }

    [Fact]
    public async Task EarlyExitDoesNotPublishSuccessOrReplaceDestination()
    {
        var root = Directory.CreateTempSubdirectory("nv-worker-exit-");
        try
        {
            var id = Guid.NewGuid();
            var path = Path.Combine(root.FullName, "keep.mp4");
            await File.WriteAllTextAsync(path, "original");
            var updates = new List<ExportEvent>();
            using (var destination = new ExportDestination(path, [], true, id))
            {
                await File.WriteAllTextAsync(destination.TemporaryPath, "incomplete");
                using var stream = new StringReader(JsonSerializer.Serialize(new ExportEvent(id, ExportEventKind.Progress, .6)));
                var terminal = await ExportClient.ReceiveAsync(stream, id, updates.Add, default);
                Assert.Null(terminal);
                Assert.Equal(.6, Assert.Single(updates).Fraction);
            }
            Assert.Equal("original", await File.ReadAllTextAsync(path));
            Assert.Empty(root.GetDirectories());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task RejectsInvalidMessagesBeforeNotifyingTheCaller()
    {
        var id = Guid.NewGuid();
        var success = new ExportEvent(id, ExportEventKind.Completed, 1, Bytes: 100);
        var serialized = JsonSerializer.Serialize(success);
        var updates = new List<ExportEvent>();
        foreach (var line in new[]
        {
            JsonSerializer.Serialize(success with { JobId = Guid.NewGuid() }),
            JsonSerializer.Serialize(success with { Version = -1 }),
            JsonSerializer.Serialize(success with { Kind = ExportEventKind.Progress }),
            JsonSerializer.Serialize(success with { Bytes = 0 }),
            JsonSerializer.Serialize(success with { Kind = ExportEventKind.ScriptLog }),
            serialized + "\n" + serialized
        })
        {
            using var stream = new StringReader(line);
            await Assert.ThrowsAsync<InvalidDataException>(() => ExportClient.ReceiveAsync(stream, id, updates.Add, default));
        }
        Assert.Empty(updates);
    }

    [Fact]
    public void RejectsAnOutputThatAliasesTheSourceFolder()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var root = Directory.CreateTempSubdirectory("nv-worker-link-");
        try
        {
            var folder = root.CreateSubdirectory("media");
            var source = Path.Combine(folder.FullName, "source.mp4");
            File.WriteAllText(source, "source");
            var alias = Directory.CreateSymbolicLink(Path.Combine(root.FullName, "alias"), folder.FullName);
            Assert.Throws<InvalidDataException>(() =>
            {
                using var destination = new ExportDestination(Path.Combine(alias.FullName, "source.mp4"), [source], true, Guid.NewGuid());
            });
        }
        finally
        {
            root.Delete(true);
        }
    }
}
