using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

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
        var shader = new VisualNode(Guid.NewGuid(), "Shader", "光效", 0, 0) { Source = "float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return (float4)1; }" };
        var group = new NoteGroupDefinition(Guid.NewGuid(), "共享");
        var scheme = new NoteGroupScheme(Guid.NewGuid(), "默认")
        {
            Groups = [group],
            Assignments = [new(active.Assets[3].Id, ["source"], [group.Id])]
        };
        var grouping = new VisualNode(Guid.NewGuid(), "NoteGroups", "分组", 0, 0) { GroupScheme = scheme };
        var child = new GraphAsset(Guid.NewGuid(), "背景", new([audio, picture, shader, grouping], []));
        var instance = new VisualNode(Guid.NewGuid(), "Subgraph", "背景", -100, 200) { GraphId = child.Id };
        var effectGraph = new GraphAsset(Guid.NewGuid(), "光晕", new([instance, midi], [])) { Kind = GraphKind.Filter };
        var originalKey = GraphReferences.InstanceId(instance.Id, grouping.Id).ToString("N");
        var effect = new EffectInstance(Guid.NewGuid(), effectGraph.Id)
        {
            GroupOverrides = new() { [originalKey] = scheme with { Name = "覆盖" } }
        };
        var clip = new Clip(Guid.NewGuid(), "片头", ClipKind.Image, 0, 8) { AssetId = image.Id, Effects = [effect] };
        var visual = new Track(Guid.NewGuid(), "演出", TrackKind.Standard) { Clips = [clip] };
        active = active with
        {
            Width = 720, Height = 1280, FrameRate = new(30), Range = new(60, 90), Export = new(Hevc: true),
            Graphs = [child, effectGraph, new(Guid.NewGuid(), "闲置", new([], []))],
            Sequence = new() { Tracks = [visual] }
        };
        var entry = catalog.SaveTemplate("舞台", original with { Document = active });
        var target = Create("我的工程", "新歌.wav", "分轨.wav", "乐谱.mid", "其他.wav");
        var tracks = target.Document.Assets;
        var document = target.Document with
        {
            Width = 800, Graph = new([], []), Range = new(2, 8, true),
            MasterId = tracks[0].Id,
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "总混", TrackKind.Standard) { Clips = [new(Guid.NewGuid(), "主轨", ClipKind.Audio, 0, 20) { AssetId = tracks[0].Id }] },
                    new(Guid.NewGuid(), "配器", TrackKind.Standard) { Clips = [new(Guid.NewGuid(), "乐谱", ClipKind.Midi, .25, 20) { AssetId = tracks[2].Id }] }
                ]
            }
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
        var score = current.Sequence.Tracks.Single(track => track.Clips.Any(c => c.Kind == ClipKind.Midi)).Clips.Single();
        Assert.Equal(.25, score.Start);
        Assert.Equal(tracks[2].Id, score.AssetId);
        Assert.Equal(6, current.Assets.Length);
        Assert.Equal(4, current.Graphs.Length);
        Assert.Equal(2, current.Scripts.Length);
        var pictureClip = current.Sequence.Tracks.Single(t => t.Clips.Any(c => c.HasPicture)).Clips.Single();
        var firstClip = once.Document.Sequence.Tracks.Single(t => t.Clips.Any(c => c.HasPicture)).Clips.Single();
        Assert.NotEqual(firstClip.Id, pictureClip.Id);
        var importedEffect = current.Graphs.Single(g => g.Id == pictureClip.Effects.Single().GraphId);
        Assert.Equal(GraphKind.Filter, importedEffect.Kind);
        var imported = importedEffect.Graph.Nodes[0];
        Assert.Equal((-100d, 200d), (imported.X, imported.Y));
        Assert.NotEqual(instance.Id, imported.Id);
        Assert.NotEqual(firstClip.Effects[0].GraphId, importedEffect.Id);
        Assert.Null(importedEffect.Graph.Nodes[1].AssetId);
        var graph = current.Graphs.Single(g => g.Id == imported.GraphId).Graph;
        Assert.Null(graph.Nodes[0].AssetId);
        var copy = current.Assets.Single(a => a.Id == graph.Nodes[1].AssetId);
        Assert.NotEqual(image.Id, copy.Id);
        Assert.Equal(copy.Id, pictureClip.AssetId);
        Assert.Equal("封面.png", File.ReadAllText(AssetCatalog.Resolve(file, copy)));
        Assert.Equal(shader.Source, current.Scripts.Single(s => s.Id == graph.Nodes[2].ScriptId).Source);
        var nested = Assert.Single(GraphReferences.NoteGroups(importedEffect, current.Graphs));
        Assert.NotEqual(originalKey, nested.Id.ToString("N"));
        Assert.Empty(nested.Node.GroupScheme!.Assignments);
        var custom = pictureClip.Effects.Single().GroupOverrides[nested.Id.ToString("N")];
        Assert.Equal("覆盖", custom.Name);
        Assert.Equal(group.Id, Assert.Single(custom.Groups).Id);
        Assert.Empty(custom.Assignments);
        var previous = TimelineFiles.Select(current, document.TimelineId);
        Assert.Equal(800, previous.Width);
        Assert.Equal(document.Sequence.Tracks.Select(t => t.Id), previous.Sequence.Tracks.Select(t => t.Id));
    }

    [Fact]
    public void ArtworkIsRemappedAndExternalChangesBlockImportBeforeFilesAreCopied()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("含曲绘", "背景.png", "无关.png");
        var image = new Clip(Guid.NewGuid(), "曲绘", ClipKind.Image, 0, 2) { AssetId = source.Document.Assets[0].Id };
        var track = new Track(Guid.NewGuid(), "视觉", TrackKind.Standard) { Clips = [image] };
        var entry = catalog.SaveTemplate("曲绘", source with
        {
            Document = source.Document with { Sequence = new() { Tracks = [track] } }
        });
        var template = catalog.OpenTimelineTemplate(entry);
        var target = Create("工作中");
        var path = Path.Combine(target.DirectoryPath, target.Document.Timelines[0].Path);
        File.AppendAllText(path, " ");
        Assert.Throws<IOException>(() => template.CreateTimeline(target));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(target.DirectoryPath, "Assets"), "*.png", SearchOption.AllDirectories));
        var result = template.CreateTimeline(ProjectStore.Open(target.Path));
        var background = Assert.Single(result.Document.Assets);
        Assert.Equal("背景.png", background.Name);
        Assert.Equal(background.Id, Assert.Single(result.Document.Sequence.Tracks.Single().Clips).AssetId);
    }

    [Fact]
    public void EmptyTemplateDoesNotMergeTheOriginalGraphOrOverwriteAnUnregisteredFile()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("空白");
        var entry = catalog.SaveTemplate("模板", source with { Document = source.Document with { Graph = new([], []) } });
        var target = Create("原作");
        var path = Path.Combine(target.DirectoryPath, "Assets/模板.nvtimeline");
        File.WriteAllText(path, "预留");
        var template = catalog.OpenTimelineTemplate(entry);
        Assert.False(template.HasCode);
        var next = template.CreateTimeline(target);
        Assert.Equal("模板 2", next.Document.TimelineName);
        Assert.Empty(next.Document.Sequence.Tracks);
        Assert.Equal("预留", File.ReadAllText(path));
    }

    [Fact]
    public void NestedArtworkAndItsOverriddenImageTravelWithTheTemplateAndKeepTargetSound()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("子合成", "默认.png", "替换.png", "片头.wav");
        var image = new Clip(Guid.NewGuid(), "默认", ClipKind.Image, 0, 3)
        {
            AssetId = source.Document.Assets[0].Id, FieldName = "图片"
        };
        var music = new Clip(Guid.NewGuid(), "原声", ClipKind.Audio, 3, 2) { AssetId = source.Document.Assets[2].Id };
        var mixed = new Track(Guid.NewGuid(), "混排", TrackKind.Standard) { Clips = [image, music] };
        var child = source.Document with { Sequence = new() { Tracks = [mixed] } };
        var instance = new Clip(Guid.NewGuid(), "实例", ClipKind.Composition, 0, 3)
        {
            CompositionId = child.TimelineId, ImageOverrides = new() { [image.Id] = source.Document.Assets[1].Id }
        };
        var parent = TimelineFiles.Create(child, "主合成") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "预合成", TrackKind.Standard) { Clips = [instance] }] }
        };
        var entry = catalog.SaveTemplate("节目", source with { Document = parent });
        var target = Create("目标", "目标.wav", "封面.png", "节目.mp4");
        var movie = new Clip(Guid.NewGuid(), "视频", ClipKind.Video, 5, 4) { AssetId = target.Document.Assets[2].Id };
        var track = mixed with
        {
            Clips = [image with { AssetId = target.Document.Assets[1].Id }, music with { AssetId = target.Document.Assets[0].Id }, movie]
        };
        var updated = target.Document with { Sequence = new() { Tracks = [track] } };
        var template = catalog.OpenTimelineTemplate(entry);
        var created = template.CreateTimeline(target with { Document = updated });
        var document = ProjectStore.Open(created.Path).Document;
        var inserted = Assert.Single(document.Sequence.Tracks[0].Clips);
        Assert.NotEqual(child.TimelineId, inserted.CompositionId);
        var nested = CompositionGraph.Resolve(document, inserted);
        var art = Assert.Single(nested.Sequence.Tracks.Single().Clips);
        Assert.Equal("替换.png", document.Assets.Single(a => a.Id == art.AssetId).Name);
        Assert.DoesNotContain(document.Assets, a => a.Name == "片头.wav");
        var sound = document.Sequence.Tracks[1].Clips;
        Assert.Equal([target.Document.Assets[0].Id, target.Document.Assets[2].Id], sound.Select(c => c.AssetId!.Value));
        Assert.All(sound, c => Assert.Equal(ClipKind.Audio, c.Kind));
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
