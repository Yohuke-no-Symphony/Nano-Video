using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class CompositionGraphTests
{
    private static TimelineSequence Row(params Clip[] clips) => new()
    {
        Tracks = [new(Guid.NewGuid(), "轨道", TrackKind.Standard) { Clips = clips }]
    };

    private static ProjectDocument Parent(TimelineSequence child, params Clip[] instances)
    {
        var timeline = new TimelineDocument(instances[0].CompositionId!.Value, "子合成", "", 720, 480, new(24))
        {
            Sequence = child
        };
        var parent = new TimelineDocument(Guid.NewGuid(), "主合成", "", 1920, 1080, new(60)) { Sequence = Row(instances) };
        return ProjectDocument.CreateDefault(parent.Name) with
        {
            TimelineId = parent.Id, TimelineName = parent.Name, Timelines = [timeline, parent], Sequence = parent.Sequence
        };
    }

    private static Clip Instance() => new(Guid.NewGuid(), "实例", ClipKind.Composition, 0, 4)
    {
        CompositionId = Guid.NewGuid()
    };

    [Fact]
    public void ActiveSequenceWinsAndCyclesReportTheWholePath()
    {
        var instance = Instance();
        var doc = Parent(Row(), instance);
        var back = instance with { Id = Guid.NewGuid(), CompositionId = doc.TimelineId };
        var child = TimelineFiles.Select(doc, instance.CompositionId!.Value) with { Sequence = Row(back) };
        var error = Assert.Throws<InvalidDataException>(() => CompositionGraph.Validate(child));
        Assert.Contains("子合成", error.Message);
        Assert.Contains("主合成", error.Message);
        var missing = doc with { Sequence = Row(Instance()) };
        Assert.Throws<InvalidDataException>(() => CompositionGraph.Validate(missing));
    }

    [Fact]
    public void ReturningAfterAReversedDependencyDoesNotRestoreTheOldCycleOnUndo()
    {
        var instance = Instance();
        var parent = Parent(Row(), instance);
        var history = new ProjectHistory();
        history.Record(parent);
        var child = TimelineFiles.Select(parent with { Sequence = Row() }, instance.CompositionId!.Value);
        var reverse = Instance() with { CompositionId = parent.TimelineId };
        var current = TimelineFiles.Select(child with { Sequence = Row(reverse) }, parent.TimelineId);
        history.Rebase(current);
        var restored = history.Undo(current);
        CompositionGraph.Validate(restored);
        Assert.Empty(restored.Sequence.Tracks[0].Clips);
        Assert.Equal(parent.TimelineId, restored.Timelines[0].Sequence.Tracks[0].Clips[0].CompositionId);
    }

    [Fact]
    public void OverridesStayLocalAcrossRenamingAndProjectRoundTrip()
    {
        var a = Instance();
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/art.png");
        var alternate = image with { Id = Guid.NewGuid(), Path = "Assets/alternate.png" };
        var original = new Clip(Guid.NewGuid(), "默认", ClipKind.Image, 0, 4)
        {
            AssetId = image.Id, FieldName = "角色", Transform = new() { X = 64 }
        };
        var b = a with { Id = Guid.NewGuid(), Start = 4, ImageOverrides = new() { [original.Id] = alternate.Id } };
        var doc = Parent(Row(original with { FieldName = "新名称" }), a, b) with { Assets = [image, alternate] };
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, doc);
            var loaded = ProjectStore.Open(file.Path).Document;
            var instances = loaded.Sequence.Tracks.Single().Clips;
            var source = CompositionGraph.Resolve(loaded, instances[0]).Sequence.Tracks.Single().Clips.Single();
            var edited = CompositionGraph.Resolve(loaded, instances[1]).Sequence.Tracks.Single().Clips.Single();
            Assert.Equal(image.Id, source.AssetId);
            Assert.Equal(alternate.Id, edited.AssetId);
            Assert.Equal(source.Transform, edited.Transform);
            Assert.Equal("新名称", edited.FieldName);
            Assert.True(ProjectReferences.UsesAsset(loaded, alternate.Id));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void DeepCopyCreatesOneChildAndOneScriptPerSourceAndRemapsFields()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "光", "namespace Demo; public class Glow {}", [])
        {
            TypeName = "Demo.Glow", Path = "Assets/Glow.cs"
        };
        var node = new VisualNode(Guid.NewGuid(), "Code", "光", 0, 0) { ScriptId = script.Id };
        var graph = new GraphAsset(Guid.NewGuid(), "渲染", new([node], [])) { Kind = GraphKind.Filter };
        var media = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/image.png");
        var art = new Clip(Guid.NewGuid(), "图像", ClipKind.Image, 0, 4)
        {
            FieldName = "角色", AssetId = media.Id, Effects = [new(Guid.NewGuid(), graph.Id)]
        };
        var a = Instance() with { ImageOverrides = new() { [art.Id] = media.Id } };
        var doc = Parent(Row(art), a, a with { Id = Guid.NewGuid(), Start = 4 }) with
        {
            Graphs = [graph], Scripts = [script], Assets = [media]
        };
        var result = TimelineFiles.Create(doc, "副本", doc.TimelineId);
        var clips = result.Sequence.Tracks[0].Clips;
        Assert.Equal(clips[0].CompositionId, clips[1].CompositionId);
        Assert.NotEqual(a.CompositionId, clips[0].CompositionId);
        var child = CompositionGraph.Resolve(result, clips[0]);
        var layer = child.Sequence.Tracks[0].Clips[0];
        Assert.NotEqual(art.Id, layer.Id);
        Assert.Equal(media.Id, clips[0].ImageOverrides[layer.Id]);
        Assert.NotEqual(graph.Id, layer.Effects[0].GraphId);
        var duplicated = result.Graphs.Single(item => item.Id == layer.Effects[0].GraphId);
        var copied = result.Scripts.Single(item => item.Id == duplicated.Graph.Nodes[0].ScriptId);
        Assert.NotEqual(script.Id, copied.Id);
        Assert.NotEqual(script.Source, copied.Source);
        Assert.Single(result.Assets);
        Assert.Equal(2, result.Scripts.Length);
        var linked = TimelineFiles.Create(doc, "关联", doc.TimelineId, linked: true);
        Assert.Equal(a.CompositionId, linked.Sequence.Tracks[0].Clips[0].CompositionId);
        Assert.Single(linked.Graphs);
    }

    [Fact]
    public void IndependentTimelineCopiesKeepEditorWindowsAndInspectorsInTheirOriginalScope()
    {
        var runtime = new ScriptAsset(Guid.NewGuid(), "Code", "Lamp",
            "namespace Show; public class Lamp { public double Gain => Levels.Default; }", [])
        {
            Path = "Assets/Lamp.cs"
        };
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Levels",
            "namespace Show; public static class Levels { public const double Default = .5; }", [])
        {
            Path = "Assets/Levels.cs"
        };
        var window = new ScriptAsset(Guid.NewGuid(), "Code", "Guides",
            """
            using NanoVideo.Scripting;
            [EditorWindowMenu("Tools/Guides", Id = "Guides")]
            public sealed class Guides : EditorWindow
            {
                public override void CreateGUI(EditorWindowContext ui) { }
            }
            """, [])
        {
            Path = "Assets/Editor/Guides.cs"
        };
        var inspector = new ScriptAsset(Guid.NewGuid(), "Code", "LampView",
            """
            using NanoVideo.Scripting;
            [CustomEditor(typeof(Show.Lamp))]
            public sealed class LampView : IInspectorEditor
            {
                public void Build(InspectorContext ui) { }
            }
            """, [])
        {
            Path = "Assets/Editor/LampView.cs"
        };
        var clip = new Clip(Guid.NewGuid(), "Lamp", ClipKind.Shape, 0, 4)
        {
            Shape = new(), Components = [new(Guid.NewGuid(), runtime.Id)]
        };
        var document = Parent(Row(clip), Instance()) with { Scripts = [runtime, helper, window, inspector] };
        var copy = TimelineFiles.Create(document, "Copy", document.TimelineId);
        var child = CompositionGraph.Resolve(copy, copy.Sequence.Tracks.Single().Clips.Single());
        var component = Assert.Single(child.Sequence.Tracks.Single().Clips.Single().Components);
        Assert.NotEqual(runtime.Id, component.ScriptId);
        Assert.Contains(copy.Scripts, s => s.Id == component.ScriptId && !s.IsEditorOnly);
        Assert.Equal(2, copy.Scripts.Count(s => s.Source.Contains("class Levels", StringComparison.Ordinal)));
        Assert.Equal(window.Id, Assert.Single(copy.Scripts, s => s.Source.Contains("EditorWindowMenu", StringComparison.Ordinal)).Id);
        Assert.Equal(inspector.Id, Assert.Single(copy.Scripts, s => s.Source.Contains("CustomEditor", StringComparison.Ordinal)).Id);
    }

    [Fact]
    public void NestedMixUsesSourceInSpeedAndChildRangeExactlyOncePerInstance()
    {
        var instance = Instance() with { Start = 3, Speed = 2, Duration = 2, SourceIn = 1 };
        var sound = new Clip(Guid.NewGuid(), "声音", ClipKind.Audio, 0, 10) { AssetId = Guid.NewGuid(), SourceIn = 4 };
        var doc = Parent(Row(sound), instance);
        doc = doc with { Timelines = [doc.Timelines[0] with { Range = new(2, 9) }, doc.Timelines[1]] };
        var mix = CompositionGraph.MixDocument(doc);
        var voice = Assert.Single(mix.Sequence.Tracks.SelectMany(t => t.Clips), c => c.Kind == ClipKind.Audio);
        Assert.Equal(3, voice.Start);
        Assert.Equal(2, voice.Duration);
        Assert.Equal(7, voice.SourceIn);
        Assert.Equal(2, voice.Speed);
    }

    [Fact]
    public void ChildAudioKeepsParentFadeAndVolumeCurvesAfterTrimming()
    {
        var instance = Instance() with
        {
            Start = 3, Duration = 3, Speed = 2, FadeIn = 2, FadeOut = 1, LocalOffset = 1, LocalDuration = 4,
            Curves = [new(nameof(Clip.Volume), [new(0, .2), new(3, .8)])]
        };
        var sound = new Clip(Guid.NewGuid(), "声音", ClipKind.Audio, 0, 10)
        {
            AssetId = Guid.NewGuid(), Volume = .75, FadeIn = 2
        };
        var mix = CompositionGraph.MixDocument(Parent(Row(sound), instance));
        var track = Assert.Single(mix.Sequence.AudibleTracks());
        var voice = Assert.Single(track.Clips);
        double Gain(double time) => mix.Sequence.Hierarchy(track).Aggregate(1d, (gain, t) =>
            gain * AnimationCurve.Sample(t.Curves, nameof(Track.Volume), time, t.Volume));
        Assert.Equal(.1, Gain(3), 8);
        Assert.Equal(.4, Gain(4), 8);
        Assert.Equal(.35, Gain(5.5), 8);
        Assert.Equal(.75, voice.Volume);
        Assert.Equal(1, voice.FadeIn);
        var muted = CompositionGraph.MixDocument(Parent(Row(sound), instance with { IncludeAudio = false }));
        Assert.Empty(muted.Sequence.AudibleTracks());
    }

    [Fact]
    public void LinkedGeneratorsShareTheirParametersUntilDetachedAndKeepLocalData()
    {
        var graph = new GraphAsset(Guid.NewGuid(), "生成器", new([], [])) { Kind = GraphKind.Generator };
        var filter = new GraphAsset(Guid.NewGuid(), "滤镜", new([], [])) { Kind = GraphKind.Filter };
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/角色.png");
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Parameters = new() { ["gain"] = .5 }, Bindings = new() { ["image"] = asset.Id }
        };
        var first = new Clip(Guid.NewGuid(), "甲", ClipKind.Effect, 0, 2)
        {
            Generator = effect, Effects = [new(Guid.NewGuid(), filter.Id)]
        };
        var second = first with
        {
            Id = Guid.NewGuid(), Start = 2,
            Generator = effect with { Id = Guid.NewGuid(), Parameters = [], Bindings = [] }, Effects = []
        };
        var doc = Parent(Row(), Instance()) with
        {
            Sequence = Row(first, second), Graphs = [graph, filter], Assets = [asset]
        };
        var linked = ClipLinks.Connect(doc, first.Id, second.Id, ClipLinkKind.Effects);
        var a = linked.Sequence.Tracks[0].Clips[0];
        var b = linked.Sequence.Tracks[0].Clips[1];
        Assert.Empty(a.Effects);
        Assert.Empty(a.Generator!.Parameters);
        Assert.Equal(asset.Id, a.Generator.Bindings["image"]);
        var updated = b with
        {
            Generator = b.Generator! with { Parameters = new() { ["gain"] = .7 } }, Effects = first.Effects
        };
        var after = ClipLinks.Propagate(linked, linked with { Sequence = Row(a, updated) });
        var detached = ClipLinks.Disconnect(after, a.Id, ClipLinkKind.Effects);
        var separate = detached.Sequence.Tracks[0].Clips[0];
        Assert.Null(separate.EffectsLink);
        Assert.NotEqual(graph.Id, separate.Generator!.GraphId);
        Assert.NotEqual(filter.Id, separate.Effects[0].GraphId);
        Assert.Equal(.7, separate.Generator.Parameters["gain"]);
        Assert.Equal(asset.Id, separate.Generator.Bindings["image"]);
        Assert.Equal(4, detached.Graphs.Length);
    }

    [Fact]
    public void UndoAndRedoAfterLeavingTheTimelineKeepUnrelatedEditsInTheLinkedChild()
    {
        var source = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 4) { Text = new("甲") { FontSize = 42 } };
        var copy = source with { Id = Guid.NewGuid(), Text = new("乙") { FontSize = 24 } };
        var instance = Instance();
        var parent = Parent(Row(source), instance) with { Sequence = Row(copy) };
        var history = new ProjectHistory();
        history.Record(parent);
        var linked = ClipLinks.Connect(parent, copy.Id, source.Id, ClipLinkKind.Style);
        history.Record(linked);
        var first = linked.Sequence.Tracks[0].Clips[0];
        var larger = first with { Text = first.Text! with { FontSize = 64 } };
        var changed = ClipLinks.Propagate(linked, linked with { Sequence = Row(larger) });
        var child = TimelineFiles.Select(changed, instance.CompositionId!.Value);
        var second = child.Sequence.Tracks[0].Clips[0];
        var renamed = second with { Text = second.Text! with { Content = "新文案" } };
        var back = TimelineFiles.Select(child with { Sequence = Row(renamed) }, parent.TimelineId);
        history.Rebase(back);
        var undone = history.Undo(back);
        var restored = undone.Timelines[0].Sequence.Tracks[0].Clips[0];
        Assert.Equal(42, restored.Text!.FontSize);
        Assert.Equal("新文案", restored.Text.Content);
        var unlinked = history.Undo(undone);
        Assert.Null(unlinked.Sequence.Tracks[0].Clips[0].StyleLink);
        Assert.Null(unlinked.Timelines[0].Sequence.Tracks[0].Clips[0].StyleLink);
        Assert.Equal(24, unlinked.Sequence.Tracks[0].Clips[0].Text!.FontSize);
        Assert.Equal(42, unlinked.Timelines[0].Sequence.Tracks[0].Clips[0].Text!.FontSize);
        var redone = history.Redo(history.Redo(unlinked));
        Assert.Equal(64, redone.Timelines[0].Sequence.Tracks[0].Clips[0].Text!.FontSize);
        Assert.Equal("新文案", redone.Timelines[0].Sequence.Tracks[0].Clips[0].Text!.Content);
    }

    [Fact]
    public void LinkOnlyRequestedAttributesAcrossTimelinesAndDetachWithoutLosingContent()
    {
        var title = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 4)
        {
            Text = new("一") { FontSize = 40, Reveal = .8 },
            Curves = [new(nameof(TextLayer.Reveal), [new(0, 0), new(.8, 1)])]
        };
        var other = new Clip(Guid.NewGuid(), "第二标题", ClipKind.Text, 4, 4)
        {
            Text = new("二") { FontSize = 32 }, Transform = new() { X = 23 }
        };
        var doc = Parent(Row(title), Instance());
        doc = doc with { Sequence = Row(other) };
        var linked = ClipLinks.Connect(doc, other.Id, title.Id, ClipLinkKind.Animation);
        var second = linked.Sequence.Tracks[0].Clips[0];
        Assert.Equal(32, second.Text!.FontSize);
        Assert.Equal(.8, second.Curves[0].Keys[1].Time.TotalSeconds);
        var both = ClipLinks.Connect(linked, other.Id, title.Id, ClipLinkKind.Style);
        var before = both.Sequence.Tracks[0].Clips[0];
        Assert.Equal(40, before.Text!.FontSize);
        Assert.Equal("二", before.Text.Content);
        var updated = before with { Curves = [new(nameof(TextLayer.Reveal), [new(0, 0), new(1.2, 1)])] };
        var after = ClipLinks.Propagate(both, both with { Sequence = Row(updated) });
        var first = after.Timelines[0].Sequence.Tracks[0].Clips[0];
        Assert.Equal(1.2, first.Curves[0].Keys[1].Time.TotalSeconds);
        Assert.Equal("一", first.Text!.Content);
        Assert.Equal(23, after.Sequence.Tracks[0].Clips[0].Transform.X);
        var detached = ClipLinks.Disconnect(after, other.Id, ClipLinkKind.Animation);
        var still = detached.Sequence.Tracks[0].Clips[0];
        Assert.Null(still.AnimationLink);
        Assert.NotNull(still.StyleLink);
        Assert.Equal(1.2, still.Curves[0].Keys[1].Time.TotalSeconds);
        var changed = ClipLinks.Propagate(detached, detached with { Sequence = Row(still with { Curves = [] }) });
        Assert.Equal(1.2, changed.Timelines[0].Sequence.Tracks[0].Clips[0].Curves[0].Keys[1].Time.TotalSeconds);
    }
}
