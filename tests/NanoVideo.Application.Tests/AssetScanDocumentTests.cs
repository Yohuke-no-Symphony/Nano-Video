using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using Xunit.Abstractions;

namespace NanoVideo.Application.Tests;

public sealed class AssetScanDocumentTests(ITestOutputHelper output) : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-scan-");

    [Fact]
    public void ScriptRefreshDoesNotReparseUnchangedTimelineAndGraphPayloads()
    {
        var file = ProjectStore.Open(Create(new string('x', 128 * 1024)).Path);
        var edited = file.Document with { Width = 1234 };
        var snapshot = file with { Document = edited };
        long Allocated(bool reload)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var result = AssetDatabase.Refresh(snapshot, reload);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(reload ? file.Document.Width : edited.Width, result.Document.Width);
            return bytes;
        }
        _ = Allocated(true);
        _ = Allocated(false);
        var full = Allocated(true);
        var refresh = Allocated(false);
        output.WriteLine($"Full refresh allocated {full} bytes, script refresh allocated {refresh} bytes.");
        Assert.True(refresh < full / 2, $"Unexpected allocations on script refresh: {refresh} of {full} bytes.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScriptRefreshValidatesChangedBytesEvenWithIdenticalLengthAndTimestamp(bool timeline)
    {
        var file = ProjectStore.Open(Create("original").Path);
        var reference = Assert.Single(timeline ? file.Document.TimelineFiles : file.Document.GraphFiles);
        var path = AssetDisk.Resolve(file.DirectoryPath, reference.Path);
        var original = File.ReadAllBytes(path);
        var modified = File.GetLastWriteTimeUtc(path);
        var invalid = original.ToArray();
        invalid[0] = (byte)'!';
        File.WriteAllBytes(path, invalid);
        File.SetLastWriteTimeUtc(path, modified);
        Assert.Throws<JsonException>(() => ScriptFiles.Refresh(file));
        Assert.Throws<JsonException>(() => ProjectStore.Open(file.Path));
        var forged = reference with { Revision = Convert.ToHexString(SHA256.HashData(invalid)) };
        var changed = timeline ? file.Document with { TimelineFiles = [forged] } : file.Document with { GraphFiles = [forged] };
        Assert.Throws<JsonException>(() => ScriptFiles.Refresh(file with { Document = changed }));
        File.WriteAllBytes(path, original);
        Assert.False(TimelineFiles.HasExternalChanges(ScriptFiles.Refresh(file)));
    }

    [Fact]
    public void OpeningDetectsAReplacementBetweenParsingAndCompletingTheScan()
    {
        var file = Create("original");
        var graph = Assert.Single(file.Document.GraphFiles);
        var path = AssetDisk.Resolve(file.DirectoryPath, graph.Path);
        var timeline = Assert.Single(file.Document.TimelineFiles);
        // Graph.nvgraph sorts before Scan.nvtimeline.
        var plan = ProjectOpenPlan.Read(file.Path, default, (_, _, relative) =>
        {
            if (relative == timeline.Path)
            {
                File.WriteAllText(path, File.ReadAllText(path).Replace("original", "replaced", StringComparison.Ordinal));
            }
        });
        Assert.Equal("original", Assert.Single(plan.File.Document.Graphs).Graph.Nodes[0].Settings["value"]);
        Assert.Throws<IOException>(() => plan.Complete(true));
        Assert.Equal("replaced", Assert.Single(ProjectStore.Open(file.Path).Document.Graphs).Graph.Nodes[0].Settings["value"]);
    }

    [Fact]
    public void ReloadAndReopenReadIndependentMutableObjectsAndIndexTheOriginalBytes()
    {
        var saved = Create("original");
        var timeline = Assert.Single(saved.Document.TimelineFiles);
        var path = AssetDisk.Resolve(saved.DirectoryPath, timeline.Path);
        var bytes = Encoding.UTF8.GetPreamble().Concat(File.ReadAllBytes(path)).ToArray();
        File.WriteAllBytes(path, bytes);
        var plan = ProjectOpenPlan.Read(saved.Path);
        var file = plan.File;
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), Assert.Single(file.Document.TimelineFiles).Revision);
        Assert.False(Directory.Exists(ProjectCache.Resolve(saved.DirectoryPath)));
        var completed = plan.Complete(true);
        completed.Document.Sequence.Tracks[0] = completed.Document.Sequence.Tracks[0] with { Name = "draft" };
        completed.Document.Graphs[0].Graph.Nodes[0].Settings["value"] = "draft";
        Check(completed, "draft");
        Check(ScriptFiles.Refresh(completed), "draft");
        Check(file, "original");
        Check(AssetDatabase.Refresh(completed), "original");
        Check(ProjectStore.Open(saved.Path), "original");

        static void Check(ProjectFile source, string value)
        {
            Assert.Equal(value, source.Document.Sequence.Tracks[0].Name);
            Assert.Equal(value, source.Document.Graphs[0].Graph.Nodes[0].Settings["value"]);
        }
    }

    private ProjectFile Create(string value)
    {
        var node = new VisualNode(Guid.NewGuid(), "Number", "Parameter", 0, 0) { Settings = new() { ["value"] = value } };
        var track = new Track(Guid.NewGuid(), value, TrackKind.Standard);
        return ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Scan") with
        {
            Graphs = [new(Guid.NewGuid(), "Graph", new([node], []))],
            Sequence = new() { Tracks = [track] }
        });
    }

    public void Dispose() => root.Delete(true);
}
