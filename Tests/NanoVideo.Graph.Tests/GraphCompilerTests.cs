using NanoVideo.Core.Graph;

namespace NanoVideo.Graph.Tests;

public sealed class GraphCompilerTests
{
    [Fact]
    public void OrdersByDependenciesRegardlessOfGroupingOrDeclarationOrder()
    {
        var graph = NodeCatalog.Default();
        var group = Guid.NewGuid();
        var nodes = graph.Nodes.Reverse().Select(node => node with { GroupId = group, Collapsed = true }).ToArray();
        var sorted = GraphCompiler.Order(graph with { Nodes = nodes }, requireOutput: true);
        var order = sorted.Select(node => node.Id).ToList();
        Assert.Equal(nodes.Length, order.Count);
        foreach (var wire in graph.Connections)
        {
            Assert.True(order.IndexOf(wire.From) < order.IndexOf(wire.To));
        }
    }

    [Fact]
    public void LabelsDoNotAffectIdentityButMissingPortsAndTypesPreventExecution()
    {
        var input = NodeCatalog.Create("Audio", 0, 0);
        var analyzer = NodeCatalog.Create("Energy", 200, 0);
        var renamed = analyzer.Ports[0] with { Name = "重命名" };
        Connection wire = new(input.Id, "audio", analyzer.Id, renamed.Id);
        NodeGraph graph = new([input, analyzer with { Ports = [renamed] }], [wire]);
        Assert.Empty(GraphCompiler.Validate(graph));
        foreach (var incompatible in new[] { renamed with { Id = "gone" }, renamed with { Type = "Layer" } })
        {
            var updated = graph with { Nodes = [input, analyzer with { Ports = [incompatible] }] };
            Assert.Contains(wire, GraphCompiler.Inspect(updated).InvalidConnections);
            Assert.Throws<InvalidDataException>(() => GraphCompiler.Order(updated));
            Assert.Same(wire, Assert.Single(updated.Connections));
        }
    }

    [Fact]
    public void ConnectionTargetsExcludeCyclesThroughWiresAndNamedVariablesInBothDirections()
    {
        var writer = NodeCatalog.Create("SetVariable", 0, 0);
        var reader = NodeCatalog.Create("GetVariable", 200, 0);
        var map = NodeCatalog.Create("Map", 400, 0);
        var free = NodeCatalog.Create("Number", 600, 0);
        var inspection = GraphCompiler.Inspect(new([writer, reader, map, free],
            [new(reader.Id, "value", map.Id, "energy")]));

        var forward = inspection.ConnectionTargets((map.Id, "value", true));
        Assert.Equal((free.Id, "value", false), Assert.Single(forward));
        var reverse = inspection.ConnectionTargets((writer.Id, "value", false));
        Assert.Equal((free.Id, "value", true), Assert.Single(reverse));
    }

    [Fact]
    public void ConnectionTargetsIgnoreMissingPortsAndAllowReplacingAnOccupiedInput()
    {
        var audio = NodeCatalog.Create("Audio", 0, 0);
        var alternate = NodeCatalog.Create("Audio", 0, 100);
        var spectrum = NodeCatalog.Create("Spectrum", 200, 0);
        var inspection = GraphCompiler.Inspect(new([audio, alternate, spectrum],
            [new(audio.Id, "audio", spectrum.Id, "audio"), new(spectrum.Id, "gone", alternate.Id, "missing")]));

        Assert.Empty(inspection.ConnectionTargets((spectrum.Id, "gone", true)));
        Assert.Empty(inspection.ConnectionTargets((audio.Id, "audio", true)));
        Assert.Equal((spectrum.Id, "audio", false),
            Assert.Single(inspection.ConnectionTargets((alternate.Id, "audio", true))));
        Assert.Equal((alternate.Id, "audio", true),
            Assert.Single(inspection.ConnectionTargets((spectrum.Id, "audio", false))));
    }

    [Fact]
    public void MarksCycleEdgesAndLeavesDownstreamConnectionIntact()
    {
        var first = NodeCatalog.Create("Map", 0, 0);
        var second = NodeCatalog.Create("Map", 200, 0);
        var last = NodeCatalog.Create("Draw", 400, 0);
        NodeGraph graph = new([last, second, first], [
            new(first.Id, "value", second.Id, "energy"),
            new(second.Id, "value", first.Id, "energy"),
            new(second.Id, "value", last.Id, "energy")
        ]);
        var inspection = GraphCompiler.Inspect(graph);
        Assert.Contains("循环依赖", Assert.Single(inspection.Errors));
        Assert.Equal(2, inspection.InvalidConnections.Count);
        Assert.DoesNotContain(graph.Connections[2], inspection.InvalidConnections);
        Assert.Throws<InvalidDataException>(() => GraphCompiler.Order(graph));
    }

    [Fact]
    public void ValidatesSingleOutputOnlyAtTheRootAndRejectsMultipleSourcesForOneInput()
    {
        var one = NodeCatalog.Create("Image", 0, 0);
        var two = NodeCatalog.Create("Image", 0, 100);
        var output = NodeCatalog.Create("Output", 200, 0);
        NodeGraph group = new([one, two], []);
        Assert.Empty(GraphCompiler.Validate(group));
        Assert.NotEmpty(GraphCompiler.Validate(group, requireOutput: true));
        NodeGraph graph = new([one, two, output], [
            new(one.Id, "layer", output.Id, "layer"), new(two.Id, "layer", output.Id, "layer")
        ]);
        Assert.Equal(2, GraphCompiler.Inspect(graph).InvalidConnections.Count);
        Assert.NotEmpty(GraphCompiler.Validate(group with { Nodes = [output, output with { Id = Guid.NewGuid() }] }));
        Assert.NotEmpty(GraphCompiler.Validate(graph with { Nodes = [one, output] }));
    }
}
