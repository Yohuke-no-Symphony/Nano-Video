using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class EffectDefaultTests
{
    [Fact]
    public async Task RealGraphDefaultFlowsThroughCompositionFieldsAndPropertyFrames()
    {
        var directory = Directory.CreateTempSubdirectory("nv-graph-default-");
        try
        {
            var file = await NightVoyage.CreateAsync(directory.FullName);
            var document = file.Document;
            var graph = Assert.Single(document.Graphs);
            var input = Assert.Single(graph.Graph.Nodes, node => node.Kind == "GraphInput" && node.Ports[0].Type == "Number");
            Assert.Equal(.86, input.Ports[0].DefaultValue!.Value, 6);
            var instance = Assert.Single(ProjectReferences.Effects(document.Sequence));
            var target = new PropertyReference(instance.Id, input.Id.ToString("N"));
            var field = Assert.Single(CompositionProperties.Fields(document), item => item.Address.Target == target);
            Assert.Equal(.86, field.Value!.Value.Scalar, 6);
            var defaults = new FramePropertySet(document);
            Assert.Equal(.86, defaults.At(0).Read(instance.Id, target.Property).Scalar, 6);
            var altered = input with { Label = "New intensity", Ports = [input.Ports[0] with { DefaultValue = .7 }] };
            var updated = graph with
            {
                Graph = graph.Graph with { Nodes = [altered, .. graph.Graph.Nodes.Where(node => node.Id != input.Id)] }
            };
            var linked = document with { Graphs = [updated] };
            var edited = EffectInputs.SetNumber(linked, instance.Id, input.Id, .25);
            Assert.Equal(.7, new FramePropertySet(linked).At(0).Read(instance.Id, target.Property).Scalar, 6);
            Assert.Equal(.25, new FramePropertySet(edited).At(0).Read(instance.Id, target.Property).Scalar, 6);
            var restored = EffectInputs.Reset(edited, instance.Id, input.Id);
            Assert.Equal(.7, new FramePropertySet(restored).At(0).Read(instance.Id, target.Property).Scalar, 6);
            Assert.Equal("New intensity", CompositionProperties.Fields(restored).Single(item => item.Address.Target == target).Label);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
