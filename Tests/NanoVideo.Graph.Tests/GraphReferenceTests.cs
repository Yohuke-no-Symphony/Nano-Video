using NanoVideo.Core.Graph;

namespace NanoVideo.Graph.Tests;

public sealed class GraphReferenceTests
{
    [Fact]
    public void FilterCanRunOnItsOwnAndAsANodeWithExplicitLayerAndExtraNumericOutput()
    {
        var filter = EffectGraphs.Create(GraphKind.Filter, "Filter");
        var picture = filter.Graph.Nodes.Single(node => node.Kind == "GraphInput");
        var output = filter.Graph.Nodes.Single(node => node.Kind == "GraphOutput");
        var strength = Subgraphs.Port(true, "Strength", "Number", 0, 150, .25);
        var amount = Subgraphs.Port(false, "Amount", "Number", 420, 150);
        filter = filter with { Graph = new([.. filter.Graph.Nodes, strength, amount],
            [.. filter.Graph.Connections, new(strength.Id, "value", amount.Id, "value")]) };
        Assert.True(filter.HasTimelineOutput);
        var standalone = EffectGraphs.Compile<object>(filter, [filter]);
        Assert.Equal(picture.Id, Assert.Single(standalone.Nodes, node => node.Kind == "EffectInput").Id);

        var parent = EffectGraphs.Create(GraphKind.Generator, "Parent");
        var image = NodeCatalog.Create("Image", 0, 0);
        var call = Subgraphs.Instance(filter, 260, 0);
        var bars = NodeCatalog.Create("Bars", 530, 150);
        var blend = NodeCatalog.Create("Blend", 780, 0);
        var result = parent.Graph.Nodes.Single(node => node.Kind == "GraphOutput");
        Assert.Equal(2, call.Ports.Count(port => port.IsOutput));
        Assert.True(Subgraphs.CanReference(parent, filter, [parent, filter]));
        parent = parent with { Graph = new([image, call, bars, blend, result],
        [
            new(image.Id, "layer", call.Id, picture.Id.ToString("N")),
            new(call.Id, amount.Id.ToString("N"), bars.Id, "energy"),
            new(call.Id, output.Id.ToString("N"), blend.Id, "bottom"),
            new(bars.Id, "layer", blend.Id, "top"),
            new(blend.Id, "layer", result.Id, "value")
        ]) };
        var program = EffectGraphs.Compile<object>(parent, [parent, filter]);
        Assert.Equal(image.Id, program.InputNode(blend, "bottom")!.Id);
        Assert.Equal(.25, NodeInputs.Value(program.InputNode(bars, "energy")!, "value"));
        Assert.False(Subgraphs.CanReference(filter, parent, [parent, filter]));
        var missing = parent with { Graph = parent.Graph with { Connections = parent.Graph.Connections[1..] } };
        var error = Assert.Throws<InvalidDataException>(() => EffectGraphs.Compile<object>(missing, [missing, filter]));
        Assert.Contains(filter.Name, error.Message);
        Assert.Contains(picture.Label, error.Message);
    }

    [Fact]
    public void TransitionExposesBothPicturesAndProgressAndCompatibilityFollowsTheExecutionEnvironment()
    {
        var parent = EffectGraphs.Create(GraphKind.Generator, "Scene");
        var transition = EffectGraphs.Create(GraphKind.Transition, "Dissolve");
        var call = Subgraphs.Instance(transition, 0, 0);
        foreach (var node in transition.Graph.Nodes.Where(node => node.Settings.ContainsKey("Role")))
        {
            var port = Assert.Single(call.Ports, port => port.Id == node.Id.ToString("N"));
            Assert.False(port.IsOutput);
            Assert.Equal(node.Settings["Role"] == "Progress" ? "Number" : "Layer", port.Type);
        }
        var property = LogicGraphs.Create(GraphKind.Property, "Property");
        var events = LogicGraphs.Create(GraphKind.Script, "Clip events");
        var vfx = VfxGraphs.Create("Snow");
        Assert.True(Subgraphs.CanReference(parent, transition, [parent, transition]));
        Assert.True(Subgraphs.CanReference(parent, property, [property]));
        Assert.True(Subgraphs.CanReference(events, property, [property]));
        Assert.False(Subgraphs.CanReference(property, transition, [transition]));
        Assert.False(Subgraphs.CanReference(parent, vfx, [vfx]));
        Assert.False(Subgraphs.CanReference(parent, events, [events]));
        var eventCall = Subgraphs.Instance(events, 150, 0);
        var wrapper = LogicGraphs.Create(GraphKind.Script, "Wrapper") with
        {
            Graph = new([eventCall, property.Graph.Nodes[1]],
                [new(eventCall.Id, eventCall.Ports.Single(port => port.IsOutput).Id, property.Graph.Nodes[1].Id, "value")])
        };
        Assert.False(Subgraphs.CanReference(property, wrapper, [events, wrapper]));
        Assert.False(Subgraphs.CanReference(parent, parent, [parent]));
    }

    [Fact]
    public void ShaderFileExposesAFunctionWithoutInliningItsStages()
    {
        var shader = ShaderGraphs.Create("Reusable");
        var sample = shader.Graph.Nodes.Single(node => node.Kind == "ShaderSample");
        var color = ShaderGraphs.Port(false, "Color", "Vector4", 720, 500);
        shader = shader with { Graph = new([.. shader.Graph.Nodes, color],
            [.. shader.Graph.Connections, new(sample.Id, "value", color.Id, "value")]) };
        var parent = ShaderGraphs.Create("Parent");
        var pixel = parent.Graph.Nodes.Single(node => node.Kind == "ShaderPixel");
        Assert.True(Subgraphs.CanReference(parent, shader, [parent, shader]));
        Assert.False(Subgraphs.CanReference(shader, parent, [parent, shader]));
        ShaderGraphs.Compile(shader, definitions: [shader]);
        var duplicate = shader with
        {
            Graph = shader.Graph with { Nodes = [.. shader.Graph.Nodes, ShaderGraphs.CreateNode("ShaderPixel", 0, 0)] }
        };
        Assert.False(Subgraphs.IsReferenceOnly(duplicate));
        Assert.Throws<InvalidDataException>(() => ShaderGraphs.Compile(duplicate));
        var call = Subgraphs.Instance(shader, 220, 0);
        Assert.Equal(color.Id.ToString("N"), Assert.Single(call.Ports).Id);
        parent = parent with { Graph = new([call, pixel], [new(call.Id, color.Id.ToString("N"), pixel.Id, "color")]) };
        ShaderGraphs.Compile(parent, definitions: [parent, shader]);
        Assert.False(Subgraphs.CanReference(EffectGraphs.Create(GraphKind.Generator, "Scene"), shader, [shader]));
    }

    [Fact]
    public void IsolatedSelectionPublishesItsResultAndKeepsTheOriginalTemplate()
    {
        var number = NodeCatalog.Create("Number", 0, 0);
        var graph = new NodeGraph([number], []);
        var (child, parent, instance) = SubgraphExtraction.Extract(graph, new HashSet<Guid> { number.Id }, "Constant", GraphKind.Filter);
        Assert.Equal(GraphKind.Filter, child.Kind);
        Assert.False(child.HasTimelineOutput);
        Assert.Equal("Number", Assert.Single(instance.Ports).Type);
        Assert.Equal(instance, Assert.Single(parent.Nodes));
        Assert.True(Subgraphs.CanReference(LogicGraphs.Create(GraphKind.Property, "Animation"), child, [child]));
    }

    [Fact]
    public void ExtractedParticleDrawRetainsColorAndMaterialInputs()
    {
        var vfx = VfxGraphs.Create("Snow");
        var draw = vfx.Graph.Nodes.Single(node => node.Kind == "VfxDraw");
        var color = NodeCatalog.Create("VfxColor", 600, 200);
        var material = NodeCatalog.Create("LoadMaterial", 600, 400);
        var graph = new NodeGraph([.. vfx.Graph.Nodes, color, material],
        [
            .. vfx.Graph.Connections,
            new(color.Id, "color", draw.Id, "startColor"),
            new(material.Id, "material", draw.Id, "material")
        ]);
        var (child, parent, instance) = SubgraphExtraction.Extract(graph, new HashSet<Guid> { draw.Id }, "Draw", vfx.Kind);
        Assert.False(child.HasTimelineOutput);
        Assert.True(Subgraphs.IsReferenceOnly(child));
        Assert.Contains(instance.Ports, port => port.Type == "VfxColor" && !port.IsOutput);
        Assert.Contains(instance.Ports, port => port.Type == "Material" && !port.IsOutput);
        VfxGraphs.Compile(vfx with { Graph = parent }, [child]);
    }

    [Fact]
    public void ExtractedParticleStageRetainsItsTypedBoundary()
    {
        var vfx = VfxGraphs.Create("Snow");
        var emit = vfx.Graph.Nodes.Single(node => node.Kind == "VfxEmit");
        var (child, parent, instance) = SubgraphExtraction.Extract(vfx.Graph, new HashSet<Guid> { emit.Id }, "Spawn", vfx.Kind);
        Assert.Equal(GraphKind.Vfx, child.Kind);
        Assert.False(child.HasTimelineOutput);
        Assert.Contains(instance.Ports, port => port.Type == "VfxSpawn" && port.IsOutput);
        Assert.Contains(instance.Ports, port => port.Type == "VfxSource" && !port.IsOutput);
        Assert.True(Subgraphs.CanReference(vfx, child, [child]));
        var expected = VfxGraphs.Compile(vfx, []).Evaluate(.25);
        Assert.Equal(expected, VfxGraphs.Compile(vfx with { Graph = parent }, [child]).Evaluate(.25));
    }
}
