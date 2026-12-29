using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class LayerEffectInstanceTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-layer-instances-");

    [Fact]
    public async Task LinkedTitleUsesIndependentOverridesAndMusicAndNeverMutatesTheSharedComposition()
    {
        var file = await NightVoyage.CreateAsync(root.FullName, includeCode: true);
        var original = file.Document;
        var clips = original.Sequence.Tracks.SelectMany(track => track.Clips).ToArray();
        var stars = clips.Single(clip => clip.Components.Length > 0);
        var title = clips.Single(clip => clip.Kind == ClipKind.Composition);
        var audio = clips.Single(clip => clip.Kind == ClipKind.Audio);
        var graph = EffectGraphs.Create(GraphKind.Filter, "Breathing");
        var plan = LayerEffectBuilder.Extract(original, stars.Id, graph, LayerEffectSelection.From(stars));
        var definition = plan.Asset.Definition!;
        var input = definition.Ports.Single(port => port.Target.Property == "gain");
        var key = input.Id.ToString("N");
        var music = definition.Ports.Single(port => port.Kind == LayerEffectPortKind.Music).Id.ToString("N");
        var linked = plan.Apply(true);
        var second = LayerEffectApplication.Create(linked, plan.Asset);
        var both = linked with { Sequence = LayerEffectApplication.Attach(linked, title.Id, second) };
        var target = both.Sequence.Tracks.SelectMany(track => track.Clips).Single(clip => clip.Id == title.Id);
        Assert.Equal(title, target with { Effects = title.Effects });
        Assert.Same(original.Timelines, both.Timelines);
        Assert.Equal(second, Assert.Single(target.Effects));
        Assert.Equal(2, ProjectReferences.ControllerBindings(both).Count());
        var expanded = LayerEffectRuntime.Expand(both);
        Assert.Equal(2, ProjectReferences.Components(expanded.Sequence).Select(item => item.Id).Distinct().Count());

        using var renderer = await FramePipeline.LoadAsync(file with { Document = both }, default, true);
        async Task<byte[]> Sample(ProjectDocument document, double firstValue, double secondValue)
        {
            var stale = renderer.PropertyInputs(document).At(1);
            Assert.Equal(firstValue, stale.Read(plan.Instance.Id, key).Scalar, 6);
            Assert.Equal(secondValue, stale.Read(second.Id, key).Scalar, 6);
            Assert.True(renderer.TryUpdateVisuals(document));
            var draw = await renderer.EvaluateAsync(new(30, document.FrameRate), default);
            using var bitmap = new SKBitmap(document.Width, document.Height);
            using var canvas = new SKCanvas(bitmap);
            draw(canvas);
            var properties = renderer.PropertyInputs(document).At(1);
            Assert.Equal(firstValue, properties.Read(plan.Instance.Id, key).Scalar, 6);
            Assert.Equal(secondValue, properties.Read(second.Id, key).Scalar, 6);
            return bitmap.Bytes;
        }
        ProjectDocument Default(ProjectDocument document, double value)
        {
            var current = document.Graphs.Single(asset => asset.Id == graph.Id).Graph;
            var nodes = current.Nodes.Select(node => node.Id != input.Id ? node :
                node with { Ports = [node.Ports[0] with { DefaultValue = value }] }).ToArray();
            return GraphEdits.Replace(document, graph.Id, current with { Nodes = nodes });
        }

        var baseline = await Sample(both, .38, .38);
        var raised = Default(both, .7);
        var brighter = await Sample(raised, .7, .7);
        Assert.False(baseline.AsSpan().SequenceEqual(brighter));
        var custom = EffectInputs.SetNumber(raised, second.Id, input.Id, .25);
        var overrides = await Sample(custom, .7, .25);
        Assert.False(brighter.AsSpan().SequenceEqual(overrides));
        var changed = Default(custom, .38);
        var isolated = await Sample(changed, .38, .25);
        Assert.False(baseline.AsSpan().SequenceEqual(isolated));
        var restored = EffectInputs.RestoreDefault(changed, second.Id, input.Id);
        var same = await Sample(restored, .38, .38);
        Assert.True(baseline.AsSpan().SequenceEqual(same));

        var replacement = new MusicReplacementPlan(restored, audio.Id);
        var other = original.Assets.Single(item => item.Kind == AssetKind.Audio && item.Id != audio.AssetId);
        var follow = replacement.Inputs.Where(item => item.OwnerId == second.Id).ToHashSet();
        Assert.Equal(MusicInputRoute.Direct, Assert.Single(follow).Route);
        var updated = replacement.Replace(new(other.Id, 0, 24), 24, null, false, follow);
        var controllers = updated.Sequence.Controllers;
        Assert.Equal(2, controllers.Length);
        var effects = ProjectReferences.Effects(updated.Sequence).ToDictionary(instance => instance.Id);
        Assert.Equal(controllers[0].Id, effects[plan.Instance.Id].Bindings[music]);
        Assert.Equal(controllers[1].Id, effects[second.Id].Bindings[music]);
        Assert.Equal(audio.AssetId, controllers[0].AssetId);
        Assert.NotNull(controllers[1].TrackId);
        Assert.Same(original.Timelines, updated.Timelines);
        Assert.Same(plan.Asset.Definition, updated.Graphs.Single(asset => asset.Id == graph.Id).Definition);
    }

    [Fact]
    public void PartialInstanceKeepsAllStagesInsideTheWindowAndDoesNotDoubleExpand()
    {
        var filter = EffectGraphs.Create(GraphKind.Filter, "Tint");
        var effect = new EffectInstance(Guid.NewGuid(), filter.Id) { Local = true };
        var source = new Clip(Guid.NewGuid(), "Source", ClipKind.Shape, 0, 5)
        {
            Shape = new(), Effects = [effect], Transform = new() { Opacity = .6, Rotation = 45 },
            Drivers = new() { ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = new(.5) }] },
            Curves =
            [
                new(nameof(ClipTransform.Rotation), [new(0, 10), new(2, 40)]),
                new(nameof(ClipTransform.Position), [new(0, new Vector2(5, 1)), new(2, new Vector2(7, 3))])
            ]
        };
        var scene = new TimelineSequence { Tracks = [new(Guid.NewGuid(), "Source", TrackKind.Standard) { Clips = [source] }] };
        var project = ProjectDocument.CreateDefault("Show") with { Graphs = [filter], Sequence = scene };
        var selection = LayerEffectSelection.From(source) with { Curves = ["Rotation", "Position"] };
        var plan = LayerEffectBuilder.Extract(project, source.Id, EffectGraphs.Create(GraphKind.Filter, "Wrap"), selection);
        var authored = plan.Apply(true);
        Assert.True(LayerEffectApplication.Create(authored, plan.Asset).Local);
        var limited = authored with
        {
            Sequence = TimelineProperties.ChangeEffect(authored.Sequence, plan.Instance.Id,
                item => item with { Start = 1, Duration = 2, Local = false })
        };
        var once = LayerEffectRuntime.Expand(limited);
        var runtime = LayerEffectRuntime.Expand(once);
        Assert.Same(once.Sequence, runtime.Sequence);
        var host = runtime.Sequence.Tracks[0].Clips[0];
        Assert.DoesNotContain("RuntimeInterval", System.Text.Json.JsonSerializer.Serialize(host));
        Assert.DoesNotContain("RuntimeExpanded", System.Text.Json.JsonSerializer.Serialize(host));
        Assert.Equal(2, host.Effects.Length);
        Assert.False(host.Effects[1].Local);
        Assert.Equal(1, host.Effects[1].Start);
        Assert.Equal(2, host.Effects[1].Duration);
        Assert.Equal(source.Transform, new PropertyFrame(runtime.Sequence, .25).Transform(source.Id));
        var start = new PropertyFrame(runtime.Sequence, 1).Transform(source.Id);
        Assert.Equal(.3, start.Opacity, 6);
        Assert.Equal(10, start.Rotation);
        Assert.Equal(new Vector2(5, 1), start.Position);
        Assert.Equal(source.Transform, new PropertyFrame(runtime.Sequence, 3).Transform(source.Id));
        foreach (var time in new[] { .25, 1, 1.5, 2.999, 3, 4.5 })
        {
            var transform = new PropertyFrame(runtime.Sequence, time).Transform(source.Id);
            var fast = TimelineEngine.TransformAt(host.Transform, host.Curves, time);
            Assert.Equal(transform.Rotation, fast.Rotation);
            Assert.Equal(transform.Position, fast.Position);
            Assert.Equal(transform.Rotation, AnimationCurve.Sample(host.Curves, "Rotation", time, host.Transform.Rotation));
            Assert.Equal(transform.Position, AnimationCurve.SampleVector(host.Curves, "Position", time, host.Transform.Position));
        }
        Assert.False(limited.Sequence.Tracks[0].Clips[0].Effects[0].Local);
        Assert.Empty(limited.Sequence.Tracks[0].Clips[0].Curves);
    }

    [Fact]
    public void InvalidDefinitionsCannotOverwriteAnExistingProjectOrReachRuntime()
    {
        var filter = EffectGraphs.Create(GraphKind.Filter, "Filter");
        var childInput = Subgraphs.Port(true, "Strength", "Number", 40, 180, .6);
        filter = filter with { Graph = filter.Graph with { Nodes = [.. filter.Graph.Nodes, childInput] } };
        var effect = new EffectInstance(Guid.NewGuid(), filter.Id);
        var source = new Clip(Guid.NewGuid(), "Source", ClipKind.Shape, 0, 3) { Shape = new(), Effects = [effect] };
        var sequence = new TimelineSequence { Tracks = [new(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [source] }] };
        var project = ProjectDocument.CreateDefault("Show") with { Graphs = [filter], Sequence = sequence };
        var plan = LayerEffectBuilder.Extract(project, source.Id, EffectGraphs.Create(GraphKind.Filter, "Wrap"),
            LayerEffectSelection.From(source));
        var file = ProjectCreationService.Create(root.FullName, plan.Apply(true));
        var graph = file.Document.Graphs.Single(item => item.Id == plan.Asset.Id);
        var path = Path.Combine(file.DirectoryPath, graph.Path);
        var before = File.ReadAllBytes(path);
        var steps = graph.Definition!;
        var declared = Assert.Single(steps.Ports);
        foreach (var invalid in new[]
        {
            steps with { Ports = [declared, declared] },
            steps with { Ports = [declared with { Target = new(Guid.NewGuid(), declared.Target.Property) }] },
            steps with { Effects = [steps.Effects[0] with { GraphId = graph.Id }] },
            steps with { OwnerId = steps.Effects[0].Id },
            steps with { Ports = [declared with { Kind = LayerEffectPortKind.Music }] }
        })
        {
            var edited = file.Document with
            {
                Graphs = file.Document.Graphs.Select(item => item != graph ? item : graph with { Definition = invalid }).ToArray()
            };
            Assert.Throws<InvalidDataException>(() => ProjectStore.Save(file with { Document = edited }));
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Throws<InvalidDataException>(() => LayerEffectRuntime.Expand(edited));
        }
    }

    [Fact]
    public void AReusedMediaPortAcceptsTheCurrentTracksAndRejectsMissingOrMismatchedSourcesBeforeAttachment()
    {
        var filter = EffectGraphs.Create(GraphKind.Filter, "Echo");
        var input = Subgraphs.Port(true, "Audio", "Audio", 0, 160);
        filter = filter with { Graph = filter.Graph with { Nodes = [.. filter.Graph.Nodes, input] } };
        var sound = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Scene.wav", false);
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Cover.png", false);
        var effect = new EffectInstance(Guid.NewGuid(), filter.Id).Bind(input.Id.ToString("N"), sound.Id);
        var source = new Clip(Guid.NewGuid(), "Picture", ClipKind.Shape, 0, 3) { Shape = new(), Effects = [effect] };
        var target = source with { Id = Guid.NewGuid(), Effects = [], Start = 3 };
        var track = new Track(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [source, target] };
        var project = ProjectDocument.CreateDefault("Show") with
        {
            Assets = [sound, image], Graphs = [filter], Sequence = new() { Tracks = [track] }
        };
        var plan = LayerEffectBuilder.Extract(project, source.Id, EffectGraphs.Create(GraphKind.Filter, "Wrap"),
            LayerEffectSelection.From(source));
        var linked = plan.Apply(true);
        var key = Assert.Single(plan.Asset.Definition!.Ports).Id.ToString("N");
        var instance = LayerEffectApplication.Create(linked, plan.Asset);
        foreach (var bad in new[] { Guid.Empty, Guid.NewGuid(), image.Id, target.Id })
        {
            Assert.Throws<InvalidDataException>(() =>
                LayerEffectApplication.Attach(linked, target.Id, instance.Bind(key, bad)));
        }
        Assert.Throws<InvalidDataException>(() => LayerEffectApplication.Attach(linked, target.Id,
            instance.Bind(key, sound.Id) with { AdditionalBindings = new() { [key] = [image.Id] } }));
        foreach (var good in new[] { sound.Id, track.Id })
        {
            var result = LayerEffectApplication.Attach(linked, target.Id, instance.Bind(key, good));
            Assert.Equal(good, Assert.Single(result.Tracks[0].Clips[1].Effects).Bindings[key]);
        }
        Assert.Empty(linked.Sequence.Tracks[0].Clips[1].Effects);
    }

    [Fact]
    public void ExternalConsumerBlocksAssociationButKeepsAnUnlinkedCopyAvailable()
    {
        var filter = EffectGraphs.Create(GraphKind.Filter, "Child");
        var effect = new EffectInstance(Guid.NewGuid(), filter.Id);
        var source = new Clip(Guid.NewGuid(), "Picture", ClipKind.Shape, 0, 3) { Shape = new(), Effects = [effect] };
        var scene = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Source", TrackKind.Standard) { Clips = [source] }],
            Parameters = [new(Guid.NewGuid(), "Current intensity", new(new(effect.Id, "intensity")))]
        };
        var project = ProjectDocument.CreateDefault("Show") with { Graphs = [filter], Sequence = scene };
        var plan = LayerEffectBuilder.Extract(project, source.Id, EffectGraphs.Create(GraphKind.Filter, "Wrap"),
            LayerEffectSelection.From(source));
        var error = Assert.Throws<InvalidOperationException>(() => plan.Apply(true));
        Assert.Contains("Current intensity", error.Message);
        Assert.Same(scene, plan.Apply(false).Sequence);
    }

    public void Dispose() => root.Delete(true);
}
