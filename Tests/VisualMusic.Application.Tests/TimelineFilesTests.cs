using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Tests;

public sealed class TimelineFilesTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-timeline-");

    [Fact]
    public void TwoCutsShareSourcesAndSubgraphButKeepIndependentTracksAndOutput()
    {
        var graph = new GraphAsset(Guid.NewGuid(), "星芒", new([], []));
        var input = new VisualNode(Guid.NewGuid(), "Subgraph", "独立实例", 10, 20) { GraphId = graph.Id };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("合集") with
        {
            Graph = new([input], []), Graphs = [graph]
        });
        var audio = Path.Combine(root.FullName, "master.wav");
        var midi = Path.Combine(root.FullName, "score.mid");
        File.WriteAllText(audio, "audio");
        File.WriteAllText(midi, "midi");
        file = AssetCatalog.Import(AssetCatalog.Import(file, audio), midi);
        var master = file.Document.MasterId;
        var full = file.Document.TimelineId;
        var cut = TimelineFiles.Create(file.Document, "竖屏版", full);
        cut = cut with
        {
            Width = 1080, Height = 1920, FrameRate = new(30000, 1001),
            Range = new(30, 45, true), Scenes = [new(Guid.NewGuid(), "开头", 0)],
            Assets = [cut.Assets[0], cut.Assets[1] with { OffsetSeconds = .75, MarchGroups = [1, 2] }],
            Graph = new([input with { X = 120 }], [])
        };
        file = ProjectStore.Persist(file with { Document = cut });
        var manifest = JsonFile.Read<ProjectDocument>(file.Path);
        Assert.Null(manifest.Graph);
        Assert.Empty(manifest.Timelines);
        Assert.Equal(2, manifest.TimelineFiles.Length);
        Assert.Equal("Assets/Graphs/星芒.vmgraph", Assert.Single(manifest.GraphFiles).Path);
        var sidecar = Path.Combine(file.DirectoryPath, "Assets/Timelines/竖屏版.vmtimeline");
        Assert.DoesNotContain(audio, File.ReadAllText(sidecar));
        var reopened = ProjectStore.Open(file.Path).Document;
        Assert.Equal(cut.TimelineId, reopened.TimelineId);
        Assert.Equal(1080, reopened.Width);
        Assert.Equal(120, reopened.Graph!.Nodes[0].X);
        Assert.Equal(new VideoRange(30, 45, true), reopened.Range);
        Assert.Equal(.75, reopened.Assets[1].OffsetSeconds);
        var source = TimelineFiles.Select(reopened, full);
        Assert.Equal(master, source.MasterId);
        Assert.Equal(1920, source.Width);
        Assert.Equal(10, source.Graph!.Nodes[0].X);
        Assert.Empty(source.Scenes);
        Assert.Empty(source.Assets[1].MarchGroups);
        Assert.Equal(0, source.Assets[1].OffsetSeconds);
        Assert.Equal(graph.Id, source.Graph.Nodes[0].GraphId);
        var back = TimelineFiles.Select(source, cut.TimelineId);
        Assert.Equal([1, 2], back.Assets[1].MarchGroups);
        Assert.Equal(cut.FrameRate, back.FrameRate);
        Assert.Throws<ArgumentException>(() => TimelineFiles.Create(source, "../目录"));
        var empty = TimelineFiles.Create(source, "空白");
        Assert.Null(empty.MasterId);
        Assert.DoesNotContain(empty.Assets, a => TimelineFiles.IsTrack(empty, a));
        Assert.Equal(2, empty.Assets.Length);
    }

    [Fact]
    public void RefreshKeepsTabOrderWhenFileNamesSortDifferently()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Z"));
        var cut = TimelineFiles.Create(file.Document, "A", file.Document.TimelineId);
        file = ProjectStore.Persist(file with { Document = cut });
        var refreshed = AssetDisk.Refresh(ProjectStore.Open(file.Path));
        Assert.Equal(cut.Timelines.Select(t => t.Id), refreshed.Document.Timelines.Select(t => t.Id));
        Assert.Equal(cut.TimelineId, refreshed.Document.TimelineId);
    }

    [Fact]
    public void RefreshFindsNestedFilesAndPreservesReferencesAfterMoves()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("刷新"));
        var dir = Path.Combine(file.DirectoryPath, "Assets", "Audio", "鼓", "近场");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "底鼓.wav");
        File.WriteAllText(path, "pulse");
        var before = AssetDisk.Refresh(file);
        var item = Assert.Single(before.Document.Assets);
        Assert.Equal("Assets/Audio/鼓/近场", AssetFolders.RelativePath(before.Document, AssetFolders.FolderOf(before.Document, item)));
        var active = before.Document.TimelineId;
        var oldName = Path.Combine(file.DirectoryPath, before.Document.Timelines[0].Path);
        File.Move(oldName, Path.Combine(file.DirectoryPath, "Assets/Timelines/新名称.vmtimeline"));
        File.Move(path, Path.Combine(dir, "底鼓2.wav"));
        var after = AssetDisk.Refresh(before);
        Assert.Equal(active, after.Document.TimelineId);
        Assert.Equal("新名称", after.Document.TimelineName);
        var moved = Assert.Single(after.Document.Assets);
        Assert.Equal(item.Id, moved.Id);
        Assert.Equal("底鼓2.wav", moved.Name);
        Assert.Equal("新名称", ProjectStore.Open(ProjectStore.Persist(after).Path).Document.TimelineName);
    }

    [Fact]
    public void ExternalTimelineChangesArePreservedUntilRefreshAndMissingGraphsCanBeRelinked()
    {
        var graph = new GraphAsset(Guid.NewGuid(), "粒子", new([], []));
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("版本冲突") with
        {
            Graphs = [graph],
            Graph = new([new VisualNode(Guid.NewGuid(), "Subgraph", "粒子", 0, 0) { GraphId = graph.Id }], [])
        });
        var timeline = file.Document.Timelines.Single();
        var path = Path.Combine(file.DirectoryPath, timeline.Path);
        JsonFile.Write(path, timeline with { Width = 1440 });
        Assert.Throws<IOException>(() => ProjectStore.Persist(file));
        Assert.Equal(1440, JsonFile.Read<TimelineDocument>(path).Width);
        var updated = ProjectStore.Persist(AssetDisk.Refresh(file));
        Assert.Equal(1440, updated.Document.Width);

        var graphPath = Path.Combine(file.DirectoryPath, updated.Document.Graphs.Single().Path);
        File.Move(graphPath, graphPath + ".bak");
        var reopened = ProjectStore.Open(file.Path);
        Assert.Empty(reopened.Document.Graphs);
        Assert.Equal(graph.Id, reopened.Document.Graph!.Nodes.Single().GraphId);
        File.Move(graphPath + ".bak", graphPath);
        Assert.Equal(graph.Id, AssetDisk.Refresh(reopened).Document.Graphs.Single().Id);
    }

    [Fact]
    public void InvalidExternalTargetsCannotBeWritten()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("路径保护"));
        var timeline = file.Document.Timelines.Single() with { Path = "Assets/Timelines/../../outside.vmtimeline" };
        Assert.Throws<InvalidDataException>(() => ProjectStore.Save(file with
        {
            Document = file.Document with { Timelines = [timeline] }
        }));
        Assert.False(File.Exists(Path.Combine(file.DirectoryPath, "outside.vmtimeline")));
    }

    public void Dispose()
    {
        root.Delete(true);
    }
}
