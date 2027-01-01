using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class GraphPropertyBindingTests
{
    [Fact]
    public void OutputDeclarationsRemainAddressableUntilConsumersAreExplicitlyRebound()
    {
        var graph = LogicGraphs.Create(GraphKind.Property, "Controls");
        var original = graph.Graph.Nodes.Single(n => n.Kind == "GraphOutput");
        var next = original with { Id = Guid.NewGuid() };
        var input = graph.Graph.Nodes.Single(n => n.Kind == "GraphInput");
        graph = graph with
        {
            Graph = new([.. graph.Graph.Nodes, next],
                [.. graph.Graph.Connections, new(input.Id, "value", next.Id, "value")])
        };
        var effect = ComponentCatalog.Get(EffectRole.PropertyGraph).Create(Guid.NewGuid(), graph.Id);
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace)
        {
            ControllerId = effect.Id, Output = original.Id.ToString("N")
        };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1)
        {
            Text = new("Title"), Effects = [effect], Drivers = new() { ["Opacity"] = [driver] }
        };
        var document = new ProjectDocument("Bindings", 24, 24, new(24))
        {
            Graphs = [graph], Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }]
            }
        };
        var removed = GraphEdits.Remove(graph.Graph, new HashSet<Guid> { original.Id });
        Assert.Throws<InvalidOperationException>(() => GraphEdits.Replace(document, graph.Id, removed));
        Assert.Throws<InvalidOperationException>(() => NanoVideo.Timeline.ClipComponents.BindGraph(document.Sequence,
            effect.Id, LogicGraphs.Create(GraphKind.Property, graph.Name)));
        var renamed = graph.Graph with
        {
            Nodes = graph.Graph.Nodes.Select(n => n.Id == original.Id ? n with { Label = "Opacity" } : n).ToArray()
        };
        var updated = GraphEdits.Replace(document, graph.Id, renamed);
        Assert.Same(driver, updated.Sequence.Tracks[0].Clips[0].Drivers["Opacity"][0]);
        var rebound = GraphInputReferences.Rebind(updated, graph.Id, original.Id, next.Id);
        var clean = GraphEdits.Replace(rebound, graph.Id, removed);
        var redirected = clean.Sequence.Tracks[0].Clips[0].Drivers["Opacity"][0];
        Assert.Equal(driver.Id, redirected.Id);
        Assert.Equal(next.Id.ToString("N"), redirected.Output);
        Assert.Equal(1, new FramePropertySet(clean).At(.5).Read(clip.Id, "Opacity").Scalar);
    }

    [Fact]
    public void ColorDriverKeepsAlphaAndItsPerInstanceChannelsAfterReopening()
    {
        var root = Directory.CreateTempSubdirectory("nv-logic-channels-");
        var rgb = GraphModes.Input("Components", "Vector3", 0, 0);
        var split = NodeCatalog.Create("SplitVector3", 180, 0);
        var combine = NodeCatalog.Create("CombineColor", 360, 0);
        var output = GraphModes.Output("Tint", "Vector4", 540, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Palette", new([rgb, split, combine, output],
        [
            new(rgb.Id, "value", split.Id, "value"),
            new(split.Id, "x", combine.Id, "r"), new(split.Id, "y", combine.Id, "g"),
            new(split.Id, "z", combine.Id, "b"), new(combine.Id, "value", output.Id, "value")
        ])) { Kind = GraphKind.Property };
        var shader = ShaderGraphs.Create("Text");
        var tint = ShaderGraphs.Property("Tint", "Vector4", 0, 0);
        tint.Settings.Add("Widget", "Color");
        shader = shader with { Graph = shader.Graph with { Nodes = [.. shader.Graph.Nodes, tint] } };
        Clip Title(string name, double at, PropertyValue value)
        {
            var controller = ComponentCatalog.Get(EffectRole.PropertyGraph).Create(Guid.NewGuid(), graph.Id) with
            {
                ExtendedParameters = new() { [rgb.Id.ToString("N")] = value }
            };
            var material = ComponentCatalog.Get(EffectRole.ShaderGraph).Create(Guid.NewGuid(), shader.Id) with
            {
                Drivers = new()
                {
                    [tint.Id.ToString("N")] = [new(Guid.NewGuid(), DriverOperation.Replace)
                    {
                        ControllerId = controller.Id, Output = output.Id.ToString("N")
                    }]
                }
            };
            return new(Guid.NewGuid(), name, ClipKind.Text, at, 1)
            {
                Text = new(name), Effects = [controller, material]
            };
        }
        var a = Title("A", 0, new(.5, .75, .25));
        var b = Title("B", 1, new(.25, .25, .75));
        var document = new ProjectDocument("Colors", 80, 64, new(30))
        {
            Graphs = [graph, shader],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Titles", TrackKind.Standard) { Clips = [a, b] }] }
        };
        try
        {
            var reopened = ProjectStore.Open(ProjectCreationService.Create(root.FullName, document).Path).Document;
            var properties = new FramePropertySet(reopened);
            PropertyValue Color(Clip clip) => properties.At(clip.Start + .2).Read(clip.Effects[1].Id, tint.Id.ToString("N"));
            Assert.Equal(new(.5, .75, .25, 1), Color(a));
            Assert.Equal(new(.25, .25, .75, 1), Color(b));
            Assert.Equal(new(.5, .75, .25, 1), Color(a));
            Assert.Equal(new(0, 0, 0, 1), properties.Default(new(a.Effects[1].Id, tint.Id.ToString("N"))));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void ChapterDriverCanBeCancelledAndRejectsAFeedbackLoop()
    {
        var marker = new TimelineMarker(Guid.NewGuid(), "Intro", .5, MarkerKind.Chapter);
        var chapter = NodeCatalog.Create("Chapter", 0, 0);
        var input = GraphModes.Input("Input", "Number", 0, 0);
        var sum = NodeCatalog.Create("Math", 200, 0);
        var output = GraphModes.Output("Elapsed", "Number", 400, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Chapter", new([chapter, input, sum, output],
        [
            new(chapter.Id, "elapsed", sum.Id, "a"), new(input.Id, "value", sum.Id, "b"),
            new(sum.Id, "value", output.Id, "value")
        ])) { Kind = GraphKind.Property };
        var effect = ComponentCatalog.Get(EffectRole.PropertyGraph).Create(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Text, 0, 3)
        {
            Text = new("Elapsed"), Effects = [effect],
            Drivers = new() { ["Rotation"] = [new(Guid.NewGuid(), DriverOperation.Replace)
            {
                ControllerId = effect.Id, Output = output.Id.ToString("N")
            }] }
        };
        FramePropertySet Inputs(Clip source) => new(new("Title", 80, 64, new(24))
        {
            Graphs = [graph], Sequence = new()
            {
                Markers = [marker],
                Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [source] }]
            }
        });
        var properties = Inputs(clip);
        Assert.Equal(.75, properties.At(1.25).Read(clip.Id, "Rotation").Scalar);
        Assert.Throws<OperationCanceledException>(() =>
            properties.At(1.25, token: new(true)).Read(clip.Id, "Rotation"));
        var cycle = effect with
        {
            Drivers = new()
            {
                [input.Id.ToString("N")] = [new(Guid.NewGuid(), DriverOperation.Replace) { Source = new(clip.Id, "Rotation") }]
            }
        };
        var cyclic = Inputs(clip with { Effects = [cycle] }).At(1.25);
        Assert.Throws<InvalidDataException>(() => cyclic.Read(clip.Id, "Rotation"));
    }
}
