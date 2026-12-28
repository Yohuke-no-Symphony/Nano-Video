using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Tests.Library;

public sealed class TimelineTemplateTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-template-");

    [Fact]
    public void ActiveTemplateVisualsFollowCurrentTracksAndSurviveRepeatedUse()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var original = Create("原作", "原曲.wav", "封面.png", "闲置.png", "原谱.mid");
        var image = original.Document.Assets[1];
        var first = original.Document with { Graph = new([], []) };
        var active = TimelineFiles.Create(first, "竖版", first.TimelineId);
        var picture = new VisualNode(Guid.NewGuid(), "Image", "曲绘", -50, 80) { AssetId = image.Id };
        var audio = new VisualNode(Guid.NewGuid(), "Audio", "原曲", 0, 0) { AssetId = active.MasterId };
        var midi = new VisualNode(Guid.NewGuid(), "Midi", "原谱", 0, 0) { AssetId = active.Assets[3].Id };
        var shader = new VisualNode(Guid.NewGuid(), "Shader", "光效", 0, 0) { Source = "half4 main(float2 p) { return half4(1); }" };
        var child = new GraphAsset(Guid.NewGuid(), "背景", new([audio, picture, shader], []));
        var instance = new VisualNode(Guid.NewGuid(), "Subgraph", "背景", -100, 200) { GraphId = child.Id };
        var scene = new SceneDefinition(Guid.NewGuid(), "片头", 0) { ImageId = image.Id };
        active = active with
        {
            Width = 720, Height = 1280, FrameRate = new(30), Range = new(60, 90), Export = new(Hevc: true),
            Graph = new([instance, midi], []), Graphs = [child, new(Guid.NewGuid(), "闲置", new([], []))],
            Scenes = [scene]
        };
        var entry = catalog.SaveTemplate("舞台", original with { Document = active });
        var target = Create("我的工程", "新歌.wav", "分轨.wav", "乐谱.mid", "其他.wav");
        var tracks = target.Document.Assets;
        var document = target.Document with
        {
            Width = 800, Graph = new([], []), Range = new(2, 8, true),
            Assets = [tracks[0], tracks[1] with { OffsetSeconds = 0.25 }, tracks[2] with { MarchGroups = [3] }, tracks[3]],
            TrackIds = [tracks[0].Id, tracks[1].Id, tracks[2].Id]
        };
        var template = catalog.OpenTimelineTemplate(entry);
        Assert.True(template.HasCode);
        var once = template.CreateTimeline(target with { Document = document });
        var twice = template.CreateTimeline(once);
        catalog.Delete(entry);
        var file = ProjectStore.Open(twice.Path);
        var current = file.Document;
        Assert.Equal(target.Path, file.Path);
        Assert.Equal("我的工程", current.Name);
        Assert.Equal(["我的工程", "舞台", "舞台 2"], current.Timelines.Select(t => t.Name));
        Assert.Equal("舞台 2", current.TimelineName);
        Assert.Equal((720, 1280, new FrameRate(30)), (current.Width, current.Height, current.FrameRate));
        Assert.True(current.Export.Hevc);
        Assert.Equal(document.Range, current.Range);
        Assert.Equal(document.MasterId, current.MasterId);
        Assert.Equal(document.TrackIds, current.TrackIds);
        Assert.Equal(.25, current.Assets[1].OffsetSeconds);
        Assert.Equal([3], current.Assets[2].MarchGroups);
        Assert.Equal(6, current.Assets.Length);
        Assert.Equal(2, current.Graphs.Length);
        Assert.Equal(2, current.Scripts.Length);
        Assert.Equal(2, current.Scenes.Concat(once.Document.Scenes).DistinctBy(s => s.Id).Count());
        var imported = current.Graph!.Nodes[0];
        Assert.Equal((-100d, 200d), (imported.X, imported.Y));
        Assert.NotEqual(instance.Id, imported.Id);
        Assert.NotEqual(once.Document.Graph!.Nodes[0].Id, imported.Id);
        Assert.Null(current.Graph.Nodes[1].AssetId);
        var graph = current.Graphs.Single(g => g.Id == imported.GraphId).Graph;
        Assert.Null(graph.Nodes[0].AssetId);
        var copy = current.Assets.Single(a => a.Id == graph.Nodes[1].AssetId);
        Assert.NotEqual(image.Id, copy.Id);
        Assert.Equal(copy.Id, Assert.Single(current.Scenes).ImageId);
        Assert.Equal("封面.png", File.ReadAllText(AssetCatalog.Resolve(file, copy)));
        Assert.Equal(shader.Source, current.Scripts.Single(s => s.Id == graph.Nodes[2].ScriptId).Source);
        var previous = TimelineFiles.Select(current, document.TimelineId);
        Assert.Equal(800, previous.Width);
        Assert.Equal(document.TrackIds, previous.TrackIds);
        Assert.Empty(previous.Graph!.Nodes);
        Assert.Empty(previous.Scenes);
    }

    [Fact]
    public void AutomaticArtworkIsBoundAndExternalChangesBlockImportBeforeFilesAreCopied()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("含曲绘", "背景.png", "无关.png");
        var image = new VisualNode(Guid.NewGuid(), "Image", "自动曲绘", 0, 0);
        var entry = catalog.SaveTemplate("曲绘", source with { Document = source.Document with { Graph = new([image], []) } });
        var template = catalog.OpenTimelineTemplate(entry);
        var target = Create("工作中");
        var path = Path.Combine(target.DirectoryPath, target.Document.Timelines[0].Path);
        File.AppendAllText(path, " ");
        Assert.Throws<IOException>(() => template.CreateTimeline(target));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(target.DirectoryPath, "Assets/Visual")));
        var result = template.CreateTimeline(ProjectStore.Open(target.Path));
        var background = Assert.Single(result.Document.Assets);
        Assert.Equal("背景.png", background.Name);
        Assert.Equal(background.Id, Assert.Single(result.Document.Graph!.Nodes).AssetId);
    }

    [Fact]
    public void EmptyTemplateDoesNotMergeTheOriginalGraphOrOverwriteAnUnregisteredFile()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("空白");
        var entry = catalog.SaveTemplate("模板", source with { Document = source.Document with { Graph = new([], []) } });
        var target = Create("原作");
        var path = Path.Combine(target.DirectoryPath, "Assets/Timelines/模板.vmtimeline");
        File.WriteAllText(path, "预留");
        var template = catalog.OpenTimelineTemplate(entry);
        Assert.False(template.HasCode);
        var next = template.CreateTimeline(target);
        Assert.Equal("模板 2", next.Document.TimelineName);
        Assert.Empty(next.Document.Graph!.Nodes);
        Assert.Equal("预留", File.ReadAllText(path));
    }

    private ProjectFile Create(string name, params string[] sources)
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault(name));
        foreach (var source in sources)
        {
            var path = Path.Combine(root.FullName, source);
            File.WriteAllText(path, source);
            file = AssetCatalog.Import(file, path);
        }
        return file;
    }

    public void Dispose() => root.Delete(true);
}
