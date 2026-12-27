using VisualMusic.Core.Frames;
using VisualMusic.Core.Graph;

namespace VisualMusic.Graph.Tests;

public sealed class SubgraphTests
{
    [Fact]
    public async Task NestedInstancesScopeVariablesAndUseDefaultsOverridesAndWires()
    {
        var input = Subgraphs.Port(true, "增益", "Number", 0, 0, 4);
        var output = Subgraphs.Port(false, "结果", "Number", 0, 0);
        var writer = NodeCatalog.Create("SetVariable", 0, 0);
        var reader = NodeCatalog.Create("GetVariable", 0, 0);
        GraphAsset leaf = new(Guid.NewGuid(), "叶片", new([input, writer, reader, output],
        [
            new(input.Id, "value", writer.Id, "value"), new(reader.Id, "value", output.Id, "value")
        ]));
        var child = Subgraphs.Instance(leaf, 0, 0);
        GraphAsset branch = new(Guid.NewGuid(), "分支", new([input, child, output],
        [
            new(input.Id, "value", child.Id, input.Id.ToString("N")),
            new(child.Id, output.Id.ToString("N"), output.Id, "value")
        ]));
        var left = Subgraphs.Instance(branch, 0, 0);
        var right = NodeInputs.WithValue(Subgraphs.Instance(branch, 0, 0), input.Id.ToString("N"), "7");
        var sum = NodeCatalog.Create("Math", 0, 0);
        var source = NodeInputs.WithValue(NodeCatalog.Create("Number", 0, 0), "value", "42");
        NodeGraph root = new([left, right, sum, source],
        [
            new(left.Id, output.Id.ToString("N"), sum.Id, "a"),
            new(right.Id, output.Id.ToString("N"), sum.Id, "b")
        ]);
        var flat = Subgraphs.Expand(root, [branch, leaf]);
        Assert.Equal(2, flat.Nodes.Count(node => node.Kind == "SetVariable"));
        Assert.Equal(flat.Nodes.Length, flat.Nodes.DistinctBy(n => n.Id).Count());
        Assert.Equal(11d, await Value(flat, sum.Id));
        var same = Subgraphs.Expand(root, [leaf, branch]);
        Assert.Equal(flat.Nodes.Select(n => n.Id), same.Nodes.Select(n => n.Id));
        var wired = root with { Connections = [.. root.Connections, new(source.Id, "value", right.Id, input.Id.ToString("N"))] };
        Assert.Equal(46d, await Value(Subgraphs.Expand(wired, [leaf, branch]), sum.Id));
        Assert.Equal("7", NodeInputs.Text(right, input.Id.ToString("N")));
    }

    [Fact]
    public void RenamesPreserveWiresAndDeletedOrRetypedPortsRemainRepairable()
    {
        var child = Subgraphs.Create("透传");
        var reference = Subgraphs.Instance(child, 0, 0);
        var image = NodeCatalog.Create("Image", 0, 0);
        var output = NodeCatalog.Create("Output", 0, 0);
        NodeGraph parent = new([image, reference, output],
        [
            new(image.Id, "layer", reference.Id, reference.Ports[0].Id),
            new(reference.Id, reference.Ports[1].Id, output.Id, "layer")
        ]);
        var input = child.Graph.Nodes[0] with { Label = "背景" };
        var renamed = child with { Graph = child.Graph with { Nodes = [input, child.Graph.Nodes[1]] } };
        Assert.Equal("背景", Subgraphs.Refresh(parent, [renamed]).Nodes[1].Ports[0].Name);
        var flat = Subgraphs.Expand(parent, [renamed]);
        Assert.Equal(new Connection(image.Id, "layer", output.Id, "layer"), Assert.Single(flat.Connections));
        var deleted = child with { Graph = new([child.Graph.Nodes[1]], []) };
        var refreshed = Subgraphs.Refresh(parent, [deleted]);
        Assert.Equal(parent.Connections, refreshed.Connections);
        Assert.Contains("失效", Assert.Throws<InvalidDataException>(() => Subgraphs.Expand(parent, [deleted])).Message);
        var changed = input with { Ports = [input.Ports[0] with { Type = "Number" }] };
        var retyped = child with { Graph = new([changed, child.Graph.Nodes[1]], []) };
        Assert.Contains("类型不匹配", Assert.Throws<InvalidDataException>(() => Subgraphs.Expand(parent, [retyped])).Message);
        Assert.Contains("找不到", Assert.Throws<InvalidDataException>(() => Subgraphs.Expand(parent, [])).Message);
    }

    [Fact]
    public void CyclesReportEntireReferenceChain()
    {
        var a = Subgraphs.Create("A");
        var b = Subgraphs.Create("B");
        var root = new NodeGraph([Subgraphs.Instance(a, 0, 0)], []);
        b = b with { Graph = root };
        a = a with { Graph = new([Subgraphs.Instance(b, 0, 0)], []) };
        Assert.Contains("A → B → A", Assert.Throws<InvalidDataException>(() => Subgraphs.Expand(root, [a, b])).Message);
        Assert.Contains("A → A", Assert.Throws<InvalidDataException>(() => Subgraphs.ValidateReferences(root, [a], a)).Message);
    }

    [Fact]
    public void ExtractPreservesSharedIncomingAndOutgoingWiresAcrossAudioBoundary()
    {
        var audio = NodeCatalog.Create("Audio", 0, 0);
        var spectrum = NodeCatalog.Create("DualSpectrum", 0, 0);
        var energy = NodeCatalog.Create("Energy", 0, 0);
        var first = NodeCatalog.Create("Bars", 0, 0);
        var second = NodeCatalog.Create("Bars", 0, 0);
        NodeGraph graph = new([audio, spectrum, energy, first, second],
        [
            new(audio.Id, "audio", spectrum.Id, "audio"), new(audio.Id, "audio", energy.Id, "audio"),
            new(spectrum.Id, "series", first.Id, "series"), new(spectrum.Id, "series", second.Id, "series"),
            new(energy.Id, "energy", first.Id, "energy")
        ]);
        var (asset, parent, reference) = SubgraphExtraction.Extract(graph, new HashSet<Guid> { spectrum.Id, energy.Id }, "双窗");
        Assert.Equal(3, reference.Ports.Length);
        var expanded = Subgraphs.Expand(parent, [asset]);
        Assert.Empty(GraphCompiler.Validate(expanded));
        Assert.Equal(2, expanded.Connections.Count(edge => edge.From == audio.Id));
        var dual = Assert.Single(expanded.Nodes, node => node.Kind == "DualSpectrum");
        Assert.Equal(2, expanded.Connections.Count(edge => edge.From == dual.Id));
    }

    [Fact]
    public async Task TimeReportsIndependentTimelineAndSourceClocksAndUpgradesLegacyPorts()
    {
        var time = NodeCatalog.Create("Time", 0, 0);
        var legacy = time with { Ports = time.Ports[..3] };
        var graph = Subgraphs.Expand(new([legacy], []), []);
        Assert.Equal(time.Ports, Assert.Single(graph.Nodes).Ports);
        var program = new FlowProgram<object>(graph, time.Id);
        FrameContext frame = new(120, new(60)) { LocalSeconds = 2, MediaSeconds = 10, TimelineProgress = .2, SourceProgress = .1 };
        foreach (var (port, expected) in new[] { ("timelineSeconds", 2d), ("sourceSeconds", 10d),
                     ("timelineProgress", .2), ("sourceProgress", .1), ("seconds", 2d), ("progress", .5) })
        {
            Assert.Equal(expected, await program.EvaluateAsync(frame, 4, port));
        }
    }

    private static async Task<double> Value(NodeGraph graph, Guid id) =>
        Assert.IsType<double>(await new FlowProgram<object>(graph, id).EvaluateAsync(new(0, new(60)), 1, "value"));
}
