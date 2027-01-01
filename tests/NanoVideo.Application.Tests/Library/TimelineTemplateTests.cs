using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

public sealed class TimelineTemplateTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-template-");

    [Fact]
    public void TextStyleAndRunFontsAreIndependentAndMissingFilesRollbackTheWholeImport()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("字幕", "背景.png");
        var styleId = Guid.NewGuid();
        var style = new TextStyle { FontAssetId = DefaultFonts.SansId };
        var text = TextStyles.SetFont(TextStyles.Apply(new("AB"), style, styleId), DefaultFonts.SerifId, [], 0, 1);
        var title = new Clip(Guid.NewGuid(), "字幕", ClipKind.Text, 0, 1) { Text = text };
        var picture = new Clip(Guid.NewGuid(), "图片", ClipKind.Image, 1, 1) { AssetId = source.Document.Assets[0].Id };
        source = ProjectStore.Persist(source with
        {
            Document = source.Document with
            {
                Resources = [new(styleId, "Assets/Title.nvstyle", JsonSerializer.Serialize(new TextStyleAsset(styleId, style)))],
                Sequence = new()
                {
                    Tracks = [new(Guid.NewGuid(), "文字", TrackKind.Standard) { Clips = [title, picture] }]
                }
            }
        });
        var entry = catalog.SaveTemplate("字幕模板", source);
        var template = catalog.OpenTimelineTemplate(entry);
        var target = Create("目标");
        var first = template.CreateTimeline(target);
        var folder = first.DirectoryPath;
        string[] Files() => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order().ToArray();
        var before = Files();
        var libraryFile = catalog.OpenTemplate(entry);
        var missing = libraryFile.Document.Resources.Single(item => item.Id == DefaultFonts.SerifId);
        File.Delete(AssetDisk.Resolve(libraryFile.DirectoryPath, missing.Path));
        Assert.ThrowsAny<IOException>(() => template.CreateTimeline(first));
        Assert.Equal(before, Files());
        catalog.Delete(entry);
        var reopened = ProjectStore.Open(first.Path);
        Assert.Equal(2, reopened.Document.Timelines.Length);
        var copied = reopened.Document.Sequence.Tracks[0].Clips[0].Text!;
        Assert.NotEqual(styleId, copied.StyleId);
        var resolved = TextStyles.Resolve(copied, reopened.Document.Resources);
        var run = TextStyles.At(resolved, 0).FontAssetId;
        var inherited = TextStyles.At(resolved, 1).FontAssetId;
        Assert.NotEqual(run, inherited);
        foreach (var id in new[] { run, inherited })
        {
            Assert.DoesNotContain(DefaultFonts.Resources, item => item.Id == id);
            var font = reopened.Document.Resources.Single(item => item.Id == id);
            Assert.True(File.Exists(AssetDisk.Resolve(folder, font.Path)));
        }
    }

    [Fact]
    public void ReapplyingTheTemplateRedirectsScriptReadsAndMarkerNodesToTheNewCopy()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("动画");
        var marker = new TimelineMarker(Guid.NewGuid(), "切换", .5, MarkerKind.Chapter);
        var markerNode = new VisualNode(Guid.NewGuid(), "Marker", "切换", 200, 0) { AssetId = marker.Id };
        var config = new ProjectResource(Guid.NewGuid(), "Assets/palette.json");
        File.WriteAllText(AssetDisk.Resolve(source.DirectoryPath, config.Path), "[2,3]");
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Color", """
            public sealed class Color
            {
                public string Label => "Assets/palette.json";
                public string Evaluate(NanoVideo.Core.Frames.FrameContext frame) =>
                    frame.AssetDatabase.ReadAllText("Assets/palette.json");
            }
            """, []) { TypeName = "Color" };
        var graph = new GraphAsset(Guid.NewGuid(), "颜色", new([script.AsNode(), markerNode], []))
        {
            Kind = GraphKind.Generator
        };
        var clip = new Clip(Guid.NewGuid(), "颜色", ClipKind.Effect, 0, 1) { Generator = new(Guid.NewGuid(), graph.Id) };
        var entry = catalog.SaveTemplate("动画模板", source with
        {
            Document = source.Document with
            {
                Scripts = [script], Resources = [config], Graphs = [graph],
                Sequence = new()
                {
                    Tracks = [new(Guid.NewGuid(), "颜色", TrackKind.Standard) { Clips = [clip] }],
                    Markers = [marker]
                }
            }
        });
        var template = catalog.OpenTimelineTemplate(entry);
        var first = template.CreateTimeline(Create("目标"));
        var second = template.CreateTimeline(first);
        catalog.Delete(entry);
        var file = ProjectStore.Open(second.Path);
        var document = file.Document;
        var generator = document.Sequence.Tracks[0].Clips[0].Generator!;
        var nodes = document.Graphs.Single(item => item.Id == generator.GraphId).Graph.Nodes;
        Assert.Equal(document.Sequence.Markers.Single().Id, nodes.Single(item => item.Kind == "Marker").AssetId);
        var code = document.Scripts.Single(item => item.Id == nodes.Single(n => n.Kind == "Code").ScriptId);
        Assert.NotEqual(first.Document.Scripts.Single().TypeName, code.TypeName);
        var copy = document.Resources.Single(item => item.Id != first.Document.Resources.Single().Id);
        Assert.NotEqual(config.Path, copy.Path);
        Assert.Contains($"ReadAllText(\"{copy.Path}\")", code.Source);
        Assert.Contains($"Label => \"{config.Path}\"", code.Source);
        Assert.Equal("[2,3]", AssetDatabase.Open(file).ReadAllText(copy.Id));
    }

    [Fact]
    public void TemplateImportsItsOwnTimelineWithoutInheritingTheTargetSoundOrRange()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var source = Create("原工程", "片头.mp4", "音效.wav");
        var movie = new Clip(Guid.NewGuid(), "片头", ClipKind.Video, 0, 4)
        {
            AssetId = source.Document.Assets[0].Id, IncludeAudio = true
        };
        var sound = new Clip(Guid.NewGuid(), "音效", ClipKind.Audio, 4, 1) { AssetId = source.Document.Assets[1].Id };
        var marker = new TimelineMarker(Guid.NewGuid(), "转场", 1, MarkerKind.Chapter);
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "模板内容", TrackKind.Standard) { Clips = [movie, sound] }],
            Markers = [marker]
        };
        var range = new VideoRange(.5, 4.5, true);
        var entry = catalog.SaveTemplate("独立时间轴", source with
        {
            Document = source.Document with { Range = range, Sequence = sequence }
        });
        var target = Create("工程", "其他音效.wav");
        var original = sound with { Id = Guid.NewGuid(), AssetId = target.Document.Assets[0].Id, Start = 0 };
        var targetDocument = target.Document with
        {
            Range = new(0, .5),
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "目标内容", TrackKind.Standard) { Clips = [original] }],
                Markers = [marker with { Name = "原标记" }]
            }
        };
        var result = catalog.OpenTimelineTemplate(entry).CreateTimeline(target with { Document = targetDocument });
        catalog.Delete(entry);
        var current = ProjectStore.Open(result.Path).Document;
        Assert.Equal(range, current.Range);
        var chapter = Assert.Single(current.Sequence.Markers);
        Assert.NotEqual(marker.Id, chapter.Id);
        Assert.Equal(marker with { Id = chapter.Id }, chapter);
        var clips = Assert.Single(current.Sequence.Tracks).Clips;
        Assert.Equal([ClipKind.Video, ClipKind.Audio], clips.Select(c => c.Kind));
        Assert.True(clips[0].IncludeAudio);
        Assert.Equal(["片头.mp4", "音效.wav"], clips.Select(c => current.Assets.Single(a => a.Id == c.AssetId).Name));
        var previous = TimelineFiles.Select(current, targetDocument.TimelineId);
        Assert.Equal(targetDocument.Range, previous.Range);
        Assert.Equal("原标记", Assert.Single(previous.Sequence.Markers).Name);
        Assert.Equal(original.AssetId, Assert.Single(Assert.Single(previous.Sequence.Tracks).Clips).AssetId);
    }

    [Fact]
    public void ActiveTemplateBindingsAreIndependentOnEveryImport()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var original = Create("原作", "原曲.wav", "封面.png", "闲置.png", "原谱.mid", "备用.mid");
        var image = original.Document.Assets[1];
        var first = original.Document with { Graph = new([], []) };
        var active = TimelineFiles.Create(first, "竖版", first.TimelineId);
        var picture = new VisualNode(Guid.NewGuid(), "Image", "曲绘", -50, 80) { AssetId = image.Id };
        var audio = new VisualNode(Guid.NewGuid(), "Audio", "原曲", 0, 0) { AssetId = active.Assets[0].Id };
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
        var scoreClip = new Clip(Guid.NewGuid(), "原谱", ClipKind.Midi, 1, 6) { AssetId = active.Assets[3].Id };
        var effect = new EffectInstance(Guid.NewGuid(), effectGraph.Id)
        {
            Bindings = new() { [midi.Id.ToString("N")] = scoreClip.Id },
            GroupOverrides = new()
            {
                [originalKey] = scheme with
                {
                    Name = "覆盖",
                    Assignments = [.. scheme.Assignments, new(active.Assets[4].Id, ["spare"], [group.Id])]
                }
            }
        };
        var clip = new Clip(Guid.NewGuid(), "片头", ClipKind.Image, 0, 8) { AssetId = image.Id, Effects = [effect] };
        var visual = new Track(Guid.NewGuid(), "演出", TrackKind.Standard) { Clips = [clip] };
        active = active with
        {
            Width = 720, Height = 1280, FrameRate = new(30), Range = new(1, 7), Export = new(Hevc: true),
            Graphs = [child, effectGraph, new(Guid.NewGuid(), "闲置", new([], []))],
            Sequence = new() { Tracks = [visual, new(Guid.NewGuid(), "演奏", TrackKind.Standard) { Clips = [scoreClip] }] }
        };
        var entry = catalog.SaveTemplate("舞台", original with { Document = active });
        var target = Create("我的工程", "新歌.wav", "分轨.wav", "乐谱.mid", "其他.wav");
        var tracks = target.Document.Assets;
        var document = target.Document with
        {
            Width = 800, Graph = new([], []), Range = new(2, 8, true),
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "环境", TrackKind.Standard) { Clips = [new(Guid.NewGuid(), "环境声", ClipKind.Audio, 0, 20) { AssetId = tracks[0].Id }] },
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
        Assert.Equal(active.Range, current.Range);
        var score = current.Sequence.Tracks.Single(track => track.Clips.Any(c => c.Kind == ClipKind.Midi)).Clips.Single();
        Assert.Equal(1, score.Start);
        Assert.NotEqual(scoreClip.Id, score.Id);
        Assert.NotEqual(once.Document.Sequence.Tracks[1].Clips[0].AssetId, score.AssetId);
        Assert.Equal(12, current.Assets.Length);
        Assert.DoesNotContain(current.Assets, asset => asset.Name == "闲置.png");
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
        var mappedMidi = importedEffect.Graph.Nodes[1];
        Assert.Equal(score.AssetId, mappedMidi.AssetId);
        Assert.Equal(score.Id, pictureClip.Effects[0].Bindings[mappedMidi.Id.ToString("N")]);
        var graph = current.Graphs.Single(g => g.Id == imported.GraphId).Graph;
        var analysis = current.Assets.Single(asset => asset.Id == graph.Nodes[0].AssetId);
        Assert.NotEqual(audio.AssetId, analysis.Id);
        Assert.Equal("原曲.wav", File.ReadAllText(AssetCatalog.Resolve(file, analysis)));
        var copy = current.Assets.Single(a => a.Id == graph.Nodes[1].AssetId);
        Assert.NotEqual(image.Id, copy.Id);
        Assert.Equal(copy.Id, pictureClip.AssetId);
        Assert.Equal("封面.png", File.ReadAllText(AssetCatalog.Resolve(file, copy)));
        Assert.Equal(shader.Source, current.Scripts.Single(s => s.Id == graph.Nodes[2].ScriptId).Source);
        var nested = Assert.Single(GraphReferences.NoteGroups(importedEffect, current.Graphs));
        Assert.NotEqual(originalKey, nested.Id.ToString("N"));
        Assert.Equal(score.AssetId, Assert.Single(nested.Node.GroupScheme!.Assignments).AssetId);
        var custom = pictureClip.Effects.Single().GroupOverrides[nested.Id.ToString("N")];
        Assert.Equal("覆盖", custom.Name);
        Assert.Equal(group.Id, Assert.Single(custom.Groups).Id);
        Assert.Equal(score.AssetId, custom.Assignments[0].AssetId);
        var alternate = current.Assets.Single(asset => asset.Id == custom.Assignments[1].AssetId);
        Assert.NotEqual(active.Assets[4].Id, alternate.Id);
        Assert.Equal("备用.mid", File.ReadAllText(AssetCatalog.Resolve(file, alternate)));
        var previous = TimelineFiles.Select(current, document.TimelineId);
        Assert.Equal(800, previous.Width);
        Assert.Equal(document.Sequence.Tracks.Select(t => t.Id), previous.Sequence.Tracks.Select(t => t.Id));
    }

    [Fact]
    public void ArtworkIsRemappedAndExternalChangesBlockImportBeforeFilesArePublished()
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
    public void NestedArtworkAndSoundTravelTogetherWithoutCopyingTargetClips()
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
        var contents = Assert.Single(nested.Sequence.Tracks).Clips;
        var art = Assert.Single(contents, c => c.Kind == ClipKind.Image);
        Assert.Equal("替换.png", document.Assets.Single(a => a.Id == art.AssetId).Name);
        var sound = Assert.Single(contents, c => c.Kind == ClipKind.Audio);
        Assert.Equal("片头.wav", document.Assets.Single(a => a.Id == sound.AssetId).Name);
        Assert.Single(document.Sequence.Tracks);
        var original = TimelineFiles.Select(document, updated.TimelineId);
        Assert.Equal(track.Clips.Select(c => c.AssetId), Assert.Single(original.Sequence.Tracks).Clips.Select(c => c.AssetId));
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
