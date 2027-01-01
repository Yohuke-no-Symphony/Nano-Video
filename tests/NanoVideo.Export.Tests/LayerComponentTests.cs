using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class LayerComponentTests
{
    [Fact]
    public async Task ExtractionPreservesTypedStagesEmptySlotsAndFrozenVfxPresetsWhileLeavingEdgesOnTheClip()
    {
        var property = EffectGraphs.Create(GraphKind.Property, "Opacity");
        var script = EffectGraphs.Create(GraphKind.Script, "On entry");
        var filter = EffectGraphs.Create(GraphKind.Filter, "Canvas");
        var preset = VfxPresets.All[0];
        var shader = ShaderGraphs.Create("Mesh");
        var tint = ShaderGraphs.Property("Tint", "Vector4", 0, 0);
        shader = shader with { Graph = shader.Graph with { Nodes = [.. shader.Graph.Nodes, tint] } };
        var entrance = Component(EffectRole.Entrance, TransitionPresets.All[0]) with { Duration = .25 };
        var exit = Component(EffectRole.Exit, TransitionPresets.All[0]) with { Duration = .25 };
        var signal = Component(EffectRole.PropertyGraph, property);
        var position = Component(EffectRole.PositionMotion);
        var tintKey = tint.Id.ToString("N");
        var mesh = Component(EffectRole.ShaderGraph, shader) with
        {
            ExtendedParameters = new() { [tintKey] = new(1, .25, .5, 1) }
        };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2)
        {
            Text = new("Title"),
            Effects =
            [
                signal, position, entrance, Component(EffectRole.ScriptMachine, script), Component(EffectRole.TextMotion),
                Component(EffectRole.ContentMaterial), Component(EffectRole.ShaderGraph), mesh,
                Component(EffectRole.VisualEffect, preset), Component(EffectRole.Graph, filter), exit
            ],
            Drivers = new()
            {
                ["Opacity"] =
                [
                    new(Guid.NewGuid(), DriverOperation.Replace)
                    {
                        ControllerId = signal.Id,
                        Output = property.Graph.Nodes.Single(node => node.Kind == "GraphOutput").Id.ToString("N")
                    }
                ]
            }
        };
        var doc = Document(clip, [property, script, shader, filter]);
        var selected = LayerEffectSelection.From(clip);
        Assert.DoesNotContain(entrance.Id, selected.Effects);
        Assert.DoesNotContain(exit.Id, selected.Effects);
        var wrapper = EffectGraphs.Create(GraphKind.Filter, "Reusable");
        var rejected = Assert.Throws<InvalidOperationException>(() => LayerEffectBuilder.Extract(doc, clip.Id, wrapper,
            selected with { Effects = [.. selected.Effects, entrance.Id] }));
        Assert.Equal(LanguageCatalog.Get("LayerEffectTransition"), rejected.Message);
        var plan = LayerEffectBuilder.Extract(doc, clip.Id, wrapper, selected);
        var linked = plan.Apply(true);
        var host = linked.Sequence.Tracks[0].Clips[0];
        Assert.Equal([plan.Instance, entrance, exit], host.Effects);
        var runtime = LayerEffectRuntime.Expand(linked).Sequence.Tracks[0].Clips[0];
        var restored = runtime.Effects.Where(e => !e.RuntimeExpanded && e.Stage != ComponentStage.Transition).ToArray();
        var original = clip.Effects.Where(e => selected.Effects.Contains(e.Id)).ToArray();
        Assert.Equal(original.Select(e => (e.Role, e.Local, e.GraphId)), restored.Select(e => (e.Role, e.Local, e.GraphId)));
        Assert.Equal(restored[0].Id, runtime.Drivers["Opacity"][0].ControllerId);
        Assert.NotSame(mesh.ExtendedParameters, restored[6].ExtendedParameters);
        Assert.Equal(mesh.ExtendedParameters![tintKey], restored[6].ExtendedParameters![tintKey]);
        Assert.NotNull(runtime.ContentMaterial);
        Assert.Null(runtime.ContentMaterial.Material);
        Assert.Contains(plan.Asset.Definition!.Ports, p => p.Target.Property == "Amplitude");
        var root = Directory.CreateTempSubdirectory("nv-layer-components-");
        try
        {
            var file = ProjectCreationService.Create(root.FullName, linked);
            using var snapshot = await VersionExport.FreezeDesignAsync(file, default);
            Assert.Contains(snapshot.File.Document.Graphs, g => g.Id == preset.Id && g.Kind == GraphKind.Vfx);
            Assert.DoesNotContain(file.Document.Graphs, g => g.Id == preset.Id);
            using var playback = await FramePipeline.LoadAsync(snapshot.File, default, true);
            var render = await playback.EvaluateAsync(new(2, linked.FrameRate), default);
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(linked.Width, linked.Height));
            render(surface.Canvas);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void AttachmentChecksRequiredContentSingleSlotsAndGraphKinds()
    {
        var shader = ShaderGraphs.Create("Shader");
        var wrapper = EffectGraphs.Create(GraphKind.Filter, "Reusable");
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2)
        {
            Text = new("Title"),
            Effects = [Component(EffectRole.TextMotion), Component(EffectRole.ContentMaterial)]
        };
        var doc = Document(clip, [shader]);
        var plan = LayerEffectBuilder.Extract(doc, clip.Id, wrapper, LayerEffectSelection.From(clip));
        var project = plan.Apply(false);
        var effect = LayerEffectApplication.Create(project, plan.Asset);
        Assert.Throws<InvalidDataException>(() => LayerEffectApplication.Attach(project, clip.Id, effect));
        var shape = clip with { Kind = ClipKind.Shape, Shape = new(), Effects = [] };
        var incompatible = Document(shape, project.Graphs);
        Assert.Throws<InvalidDataException>(() => LayerEffectApplication.Attach(incompatible, clip.Id, effect));
        var wrong = clip with { Effects = [Component(EffectRole.ScriptMachine, shader)] };
        var invalid = Document(wrong, [shader]);
        Assert.Throws<InvalidOperationException>(() => LayerEffectBuilder.Extract(invalid, wrong.Id, wrapper,
            LayerEffectSelection.From(wrong)));
    }

    private static EffectInstance Component(EffectRole role, GraphAsset? graph = null) =>
        ComponentCatalog.Get(role).Create(Guid.NewGuid(), graph?.Id ?? Guid.Empty);

    private static ProjectDocument Document(Clip clip, GraphAsset[] graphs) => new("Components", 64, 64, new(4))
    {
        Graphs = graphs,
        Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
    };
}
