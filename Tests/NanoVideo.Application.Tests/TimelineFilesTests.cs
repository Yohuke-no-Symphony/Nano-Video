using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class TimelineFilesTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-timeline-");

    [Theory]
    [InlineData("{\"FormatVersion\":2}")]
    [InlineData("{\"FormatVersion\":3}")]
    [InlineData("{\"FormatVersion\":4}")]
    [InlineData("{}")]
    public void UnsupportedManifestAndBackupAreRejectedWithoutChanges(string json)
    {
        var current = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("新工程"));
        var path = Path.Combine(root.FullName, "旧版.nvproj");
        File.WriteAllText(path, json);
        Assert.Throws<InvalidDataException>(() => ProjectStore.Open(path));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Restore(current, path));
        Assert.Equal(json, File.ReadAllText(path));
    }

    [Fact]
    public void InspectorOrderSurvivesTimelineStorageAndFollowsCopiedIds()
    {
        var effect = ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid());
        var id = Guid.NewGuid();
        var clip = new Clip(id, "标题", ClipKind.Text, 0, 4)
        {
            Text = new("标题"), Mask = new(), Effects = [effect],
            InspectorOrder = [new("Effect", effect.Id), new("Mask", id), new("Content", id)]
        };
        var filter = new EffectInstance(Guid.NewGuid(), Guid.Empty);
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Clips = [clip], Effects = [filter], InspectorOrder = [new("Effect", filter.Id)]
        };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("排序") with
        {
            Sequence = new() { Tracks = [track] }
        });
        var original = ProjectStore.Open(file.Path).Document;
        var restored = Assert.Single(original.Sequence.Tracks);
        Assert.Equal(track.InspectorOrder, restored.InspectorOrder);
        Assert.Equal(clip.InspectorOrder, Assert.Single(restored.Clips).InspectorOrder);
        var duplicate = TimelineFiles.Create(original, "副本", original.TimelineId, linked: true);
        var saved = ProjectStore.Persist(file with { Document = duplicate });
        var copied = Assert.Single(ProjectStore.Open(saved.Path).Document.Sequence.Tracks);
        var copiedClip = Assert.Single(copied.Clips);
        Assert.NotEqual(id, copiedClip.Id);
        Assert.NotEqual(effect.Id, Assert.Single(copiedClip.Effects).Id);
        Assert.NotEqual(filter.Id, Assert.Single(copied.Effects).Id);
        Assert.Equal(new ComponentOrderKey("Effect", copied.Effects[0].Id), Assert.Single(copied.InspectorOrder!));
        Assert.Equal([new("Effect", copiedClip.Effects[0].Id), new("Mask", copiedClip.Id),
            new("Content", copiedClip.Id)], copiedClip.InspectorOrder!);
    }

    [Fact]
    public void MediaRegistrationDoesNotAlterEitherTimeline()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("精选"));
        var original = file.Document.TimelineId;
        file = file with { Document = TimelineFiles.Create(file.Document, "第二版") with { Range = new(4, 16, true) } };
        foreach (var name in new[] { "master.wav", "score.mid", "event.json", "image.jpg", "movie.mp4" })
        {
            var path = Path.Combine(root.FullName, name);
            File.WriteAllText(path, Path.GetExtension(path) == ".json"
                ? """{"duration":1,"bpm":100,"beatsPerBar":4,"bars":1,"tracks":[]}"""
                : Path.GetFileName(path));
            file = AssetCatalog.Import(file, path, false);
        }
        Assert.DoesNotContain(file.Document.Assets, a => TimelineFiles.IsTrack(file.Document, a));
        var reopened = AssetDisk.Refresh(ProjectStore.Open(ProjectStore.Persist(file).Path)).Document;
        Assert.Equal(new VideoRange(4, 16, true), reopened.Range);
        Assert.Equal([AssetKind.Audio, AssetKind.Midi, AssetKind.Midi, AssetKind.Image, AssetKind.Video],
            reopened.Assets.Select(a => a.Kind));
        Assert.All(reopened.Timelines, t =>
        {
            Assert.Null(t.MasterId);
            Assert.Empty(t.Sequence.Tracks);
        });
        Assert.Equal(new VideoRange(), TimelineFiles.Select(reopened, original).Range);
    }

    [Fact]
    public void BindingsAcceptTimelineSourcesAndProtectAssetsUsedOnlyInOtherCuts()
    {
        var audio = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "song.wav", true);
        var score = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "data.json", true);
        var sampled = new Clip(Guid.NewGuid(), "谱", ClipKind.Midi, 0, 1) { AssetId = score.Id };
        var marker = new TimelineMarker(Guid.NewGuid(), "段", 0, MarkerKind.Chapter);
        var track = new Track(Guid.NewGuid(), "谱面", TrackKind.Standard) { Clips = [sampled] };
        var node = new VisualNode(Guid.NewGuid(), "Audio", "独立采样", 0, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "生成器", new([node], [])) { Kind = GraphKind.Generator };
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Bindings = new()
            {
                [node.Id.ToString("N")] = audio.Id, ["clip"] = sampled.Id,
                ["marker"] = marker.Id, ["track"] = track.Id
            }
        };
        var visual = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "光轨", ClipKind.Effect, 0, 1) { Generator = effect }]
        };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("采样") with
        {
            Sequence = new() { Tracks = [visual, track], Markers = [marker] },
            Graphs = [graph], Assets = [audio, score]
        });
        var active = ProjectStore.Open(file.Path).Document;
        Assert.Empty(AssetCatalog.BindingIssues(active, true));
        Assert.Equal(2, ProjectReferences.Media(active.Sequence).Distinct().Count());
        var other = TimelineFiles.Create(active, "空白");
        Assert.True(ProjectReferences.UsesAsset(other, audio.Id));
        Assert.True(ProjectReferences.UsesAsset(other, score.Id));
        Assert.True(ProjectReferences.UsesGraph(other, graph.Id));
        var broken = active with { Sequence = active.Sequence with { Markers = [] } };
        Assert.Contains("marker", Assert.Single(AssetCatalog.BindingIssues(broken)));
    }

    [Fact]
    public void BackupCapturesUnsavedClipsAndMarkersInsteadOfStaleSidecarState()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("历史"));
        var marker = new TimelineMarker(Guid.NewGuid(), "第二章", 9, MarkerKind.Chapter);
        var visual = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "片段", ClipKind.Effect, 0, 18)]
        };
        var edit = file.Document with { Sequence = new() { Tracks = [visual], Markers = [marker] } };
        var backup = ProjectStore.Backup(file with { Document = edit }, 1);
        var restored = ProjectStore.Restore(file, backup).Document.Sequence;
        Assert.Equal(marker, Assert.Single(restored.Markers));
        Assert.Equal(18, Assert.Single(Assert.Single(restored.Tracks).Clips).Duration);
        Assert.Empty(ProjectStore.Open(file.Path).Document.Sequence.Tracks);
    }

    [Fact]
    public void DuplicatingATimelineRemapsInternalBindingsAndIsolatesEdits()
    {
        var marker = new TimelineMarker(Guid.NewGuid(), "副歌", 9, MarkerKind.Chapter);
        var graph = new GraphAsset(Guid.NewGuid(), "淡入", new([], [])) { Kind = GraphKind.Transition };
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "art.png", true);
        var left = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 0, 10) { AssetId = image.Id };
        var right = left with { Id = Guid.NewGuid(), Start = 8, Name = "B" };
        var group = new Track(Guid.NewGuid(), "合成", TrackKind.Group);
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Bindings = new() { ["Anchor"] = left.Id, ["Chapter"] = marker.Id, ["Image"] = image.Id },
            VectorParameters = new() { ["Position"] = new(1, 2) },
            Parameters = new() { ["Mix"] = .25 }, Curves = [new("Mix", [new(0, 0), new(2, 1)])]
        };
        var transition = new Transition(Guid.NewGuid(), left.Id, right.Id, 2, effect);
        var track = new Track(Guid.NewGuid(), "曲绘", TrackKind.Standard)
        {
            ParentId = group.Id, Clips = [left, right], Transitions = [transition]
        };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原片") with
        {
            Sequence = new() { Tracks = [group, track], Markers = [marker] }, Assets = [image], Graphs = [graph]
        });
        var other = TimelineFiles.Create(file.Document, "复制", file.Document.TimelineId);
        var copy = other.Sequence.Tracks[1];
        Assert.NotEqual(track.Id, copy.Id);
        Assert.NotEqual(group.Id, copy.ParentId);
        Assert.Equal(other.Sequence.Tracks[0].Id, copy.ParentId);
        var fade = copy.Transitions.Single();
        Assert.NotEqual(transition.Id, fade.Id);
        Assert.Equal(copy.Clips[0].Id, fade.LeftId);
        Assert.Equal(copy.Clips[1].Id, fade.RightId);
        Assert.NotEqual(effect.Id, fade.Effect.Id);
        Assert.NotEqual(graph.Id, fade.Effect.GraphId);
        Assert.Contains(other.Graphs, definition => definition.Id == fade.Effect.GraphId);
        Assert.Equal(copy.Clips[0].Id, fade.Effect.Bindings["Anchor"]);
        Assert.Equal(image.Id, fade.Effect.Bindings["Image"]);
        Assert.Equal(other.Sequence.Markers[0].Id, fade.Effect.Bindings["Chapter"]);
        Assert.NotEqual(marker.Id, other.Sequence.Markers[0].Id);
        fade.Effect.Parameters["Mix"] = .75;
        fade.Effect.VectorParameters["Position"] = new(10, 20);
        fade.Effect.Curves[0].Keys[0] = new(0, .5);
        Assert.Equal(.25, effect.Parameters["Mix"]);
        Assert.Equal(new Vector2(1, 2), effect.VectorParameters["Position"]);
        Assert.Equal(0, effect.Curves[0].Keys[0].Value);
    }

    [Fact]
    public void TwoCutsShareGraphFilesButKeepIndependentClipsAndOutput()
    {
        var graph = new GraphAsset(Guid.NewGuid(), "星芒", new([], []));
        var input = new VisualNode(Guid.NewGuid(), "Subgraph", "独立实例", 10, 20) { GraphId = graph.Id };
        var effect = new GraphAsset(Guid.NewGuid(), "叠加", new([input], [])) { Kind = GraphKind.Filter };
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "still.png", true);
        var clip = new Clip(Guid.NewGuid(), "片段", ClipKind.Image, 0, 10) { AssetId = image.Id };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("合集") with
        {
            Sequence = new() { Tracks = [track] }, Graphs = [graph, effect], Assets = [image]
        });
        var full = file.Document.TimelineId;
        var cut = TimelineFiles.Create(file.Document, "竖屏版", full) with
        {
            Width = 1080, Height = 1920, FrameRate = new(30000, 1001),
            Range = new(30, 45, true),
            Sequence = new() { Tracks = [track with { Clips = [clip with { Start = 5 }] }] }
        };
        file = ProjectStore.Persist(file with { Document = cut });
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(file.Path));
        var metadata = manifest.RootElement;
        Assert.Equal(ProjectDocument.CURRENT_VERSION, metadata.GetProperty("FormatVersion").GetInt32());
        foreach (var key in new[] { "Sequence", "Timelines", "Graphs", "MasterId", "Export", "Range", "Width", "FrameRate" })
        {
            Assert.False(metadata.TryGetProperty(key, out _));
        }
        Assert.Equal(2, metadata.GetProperty("TimelineFiles").GetArrayLength());
        Assert.Equal(["Assets/星芒.nvgraph", "Assets/叠加.nvgraph"],
            metadata.GetProperty("GraphFiles").EnumerateArray().Select(g => g.GetProperty("Path").GetString()));
        var sidecar = Path.Combine(file.DirectoryPath, "Assets/竖屏版.nvtimeline");
        Assert.DoesNotContain("still.png", File.ReadAllText(sidecar));
        Assert.DoesNotContain("\"Scenes\"", File.ReadAllText(sidecar));
        var reopened = ProjectStore.Open(file.Path).Document;
        Assert.Equal(cut.TimelineId, reopened.TimelineId);
        Assert.Equal(1080, reopened.Width);
        Assert.Equal(5, reopened.Sequence.Tracks.Single().Clips.Single().Start);
        Assert.Equal(new VideoRange(30, 45, true), reopened.Range);
        var source = TimelineFiles.Select(reopened, full);
        Assert.Equal(1920, source.Width);
        Assert.Equal(0, source.Sequence.Tracks.Single().Clips.Single().Start);
        Assert.Equal(graph.Id, source.Graphs.Single(g => g.Id == effect.Id).Graph.Nodes.Single().GraphId);
        var back = TimelineFiles.Select(source, cut.TimelineId);
        Assert.Equal(cut.FrameRate, back.FrameRate);
        Assert.Throws<ArgumentException>(() => TimelineFiles.Create(source, "../目录"));
        var empty = TimelineFiles.Create(source, "空白");
        Assert.Null(empty.MasterId);
        Assert.Empty(empty.Sequence.Tracks);
        Assert.Single(empty.Assets);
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
        var dir = Path.Combine(file.DirectoryPath, "Assets", "Media", "Audio", "鼓", "近场");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "底鼓.wav");
        File.WriteAllText(path, "pulse");
        var before = AssetDisk.Refresh(file);
        var item = Assert.Single(before.Document.Assets);
        Assert.Equal("Assets/Media/Audio/鼓/近场", AssetFolders.RelativePath(before.Document, AssetFolders.FolderOf(before.Document, item)));
        var active = before.Document.TimelineId;
        var oldName = Path.Combine(file.DirectoryPath, before.Document.Timelines[0].Path);
        File.Move(oldName, Path.Combine(file.DirectoryPath, "Assets/新名称.nvtimeline"));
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
            Graphs = [graph, new(Guid.NewGuid(), "粒子效果", new([new VisualNode(Guid.NewGuid(), "Subgraph", "粒子", 0, 0) { GraphId = graph.Id }], [])) { Kind = GraphKind.Generator }]
        });
        var timeline = file.Document.Timelines.Single();
        var path = Path.Combine(file.DirectoryPath, timeline.Path);
        JsonFile.Write(path, timeline with { Width = 1440 });
        Assert.Throws<IOException>(() => ProjectStore.Persist(file));
        Assert.Equal(1440, JsonFile.Read<TimelineDocument>(path).Width);
        var updated = ProjectStore.Persist(AssetDisk.Refresh(file));
        Assert.Equal(1440, updated.Document.Width);

        var graphPath = Path.Combine(file.DirectoryPath, updated.Document.Graphs.Single(g => g.Id == graph.Id).Path);
        File.Move(graphPath, graphPath + ".bak");
        var reopened = ProjectStore.Open(file.Path);
        Assert.Equal(graph.Id, Assert.Single(reopened.Document.Graphs).Graph.Nodes.Single().GraphId);
        File.Move(graphPath + ".bak", graphPath);
        Assert.Contains(AssetDisk.Refresh(reopened).Document.Graphs, g => g.Id == graph.Id);
    }

    [Fact]
    public void CyclicExternalGraphFilesAreRejectedWhileMissingFilesRemainRecoverable()
    {
        var child = new GraphAsset(Guid.NewGuid(), "子图", new([], []));
        var reference = new VisualNode(Guid.NewGuid(), "Subgraph", "子图", 0, 0) { GraphId = child.Id };
        var parent = new GraphAsset(Guid.NewGuid(), "父图", new([reference], []));
        var file = ProjectCreationService.Create(root.FullName,
            ProjectDocument.CreateDefault("外部引用") with { Graphs = [child, parent] });
        var path = Path.Combine(file.DirectoryPath, file.Document.Graphs.Single(g => g.Id == child.Id).Path);
        var cycle = child with { Graph = new([reference with { GraphId = parent.Id }], []) };
        JsonFile.Write(path, cycle);
        Assert.Contains("循环", Assert.Throws<InvalidDataException>(() => ProjectStore.Open(file.Path)).Message);
        Assert.Contains("循环", Assert.Throws<InvalidDataException>(() => AssetDisk.Refresh(file)).Message);
        Assert.Equal(parent.Id, JsonFile.Read<GraphAsset>(path).Graph.Nodes.Single().GraphId);
    }

    [Fact]
    public void DormantGraphBindingsDoNotBlockAnotherTimeline()
    {
        var node = new VisualNode(Guid.NewGuid(), "Image", "失效图像", 0, 0) { AssetId = Guid.NewGuid() };
        var generator = new GraphAsset(Guid.NewGuid(), "失效图", new([node], [])) { Kind = GraphKind.Generator };
        var clip = new Clip(Guid.NewGuid(), "效果", ClipKind.Effect, 0, 1) { Generator = new(Guid.NewGuid(), generator.Id) };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("多时间线") with
        {
            Graphs = [generator], Sequence = new() { Tracks = [track] }
        });
        Assert.Single(AssetCatalog.BindingIssues(file.Document));
        var other = TimelineFiles.Create(file.Document, "另一作品");
        Assert.Empty(AssetCatalog.BindingIssues(other));
        Assert.Single(AssetCatalog.BindingIssues(other, true));
    }

    [Fact]
    public void InvalidExternalTargetsCannotBeWritten()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("路径保护"));
        var timeline = file.Document.Timelines.Single() with { Path = "Assets/../../outside.nvtimeline" };
        Assert.Throws<InvalidDataException>(() => ProjectStore.Save(file with
        {
            Document = file.Document with { Timelines = [timeline] }
        }));
        Assert.False(File.Exists(Path.Combine(file.DirectoryPath, "outside.nvtimeline")));
    }

    public void Dispose()
    {
        root.Delete(true);
    }
}
