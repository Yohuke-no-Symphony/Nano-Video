using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Export.Worker;

namespace NanoVideo.Export.Tests;

public sealed class WorkerProtocolTests
{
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
