using NanoVideo.Core.Graph;

namespace NanoVideo.Graph.Tests;

public sealed class GraphBlackboardTests
{
    [Fact]
    public void MoveUsesFinalInputIndexAndKeepsSystemPortsAndWiresInPlace()
    {
        var first = Subgraphs.Port(true, "速度", "Number", 0, 0, 3);
        var second = Subgraphs.Port(true, "背景", "Layer", 0, 50);
        var third = Subgraphs.Port(true, "音乐", "Audio", 0, 100);
        var system = Subgraphs.Port(true, "转场进度", "Number", 0, 150) with { Settings = new() { ["Role"] = "Progress" } };
        var draw = NodeCatalog.Create("Draw", 250, 0);
        NodeGraph graph = new([first, system, second, draw, third], [new(first.Id, "value", draw.Id, "energy")]);

        var moved = GraphBlackboard.Move(graph, first.Id, 2);
        Assert.Equal([second, third, first], GraphBlackboard.Inputs(moved));
        Assert.Equal([second, system, third, draw, first], moved.Nodes);
        Assert.Same(graph.Connections, moved.Connections);
        Assert.Equal(graph.Nodes, GraphBlackboard.Move(moved, first.Id, 0).Nodes);
        Assert.Same(graph, GraphBlackboard.Move(graph, system.Id, 2));
        Assert.Same(graph, GraphBlackboard.Remove(graph, system.Id));
        Assert.Throws<InvalidDataException>(() => GraphBlackboard.Read(system, 0, 0));
    }

    [Fact]
    public void RefreshFollowsStableIdsAndRemoveCleansDirectAndIndirectWires()
    {
        var input = Subgraphs.Port(true, "增益", "Number", 0, 0);
        var first = GraphBlackboard.Read(input, 200, 50);
        var second = GraphBlackboard.Read(input, 200, 100);
        var other = input with { Id = Guid.NewGuid() };
        var retained = GraphBlackboard.Read(other, 200, 150);
        var shader = NodeCatalog.Create("Shader", 450, 0);
        var output = Subgraphs.Port(false, "画面", "Layer", 700, 0);
        var renamed = Subgraphs.Port(true, "亮度", "Number", 0, 0, 2) with { Id = input.Id };
        NodeGraph graph = new([renamed, first, second, other, retained, shader, output],
        [
            new(input.Id, "value", shader.Id, "energy"), new(first.Id, "value", shader.Id, "motion"),
            new(second.Id, "value", shader.Id, "progress"), new(shader.Id, "layer", output.Id, "value")
        ]);

        var updated = Subgraphs.Refresh(graph, []);
        Assert.Same(updated, GraphBlackboard.Refresh(updated));
        foreach (var reader in updated.Nodes.Where(node => node.BlackboardInputId == input.Id))
        {
            Assert.Equal("亮度", reader.Label);
            Assert.Equal(renamed.Ports, reader.Ports);
        }
        Assert.Equal(first.Id, updated.Nodes[1].Id);
        Assert.Same(retained, updated.Nodes[4]);
        var program = EffectGraphs.Compile<object>(new(Guid.NewGuid(), "生成图", updated), []);
        Assert.Same(program.InputNode(shader, "energy"), program.InputNode(shader, "motion"));
        Assert.Equal(input.Id, program.InputNode(shader, "progress")!.Id);
        Assert.Single(program.Nodes, node => node.Kind == "EffectInput");
        Assert.DoesNotContain(program.Nodes, node => node.Kind == "BlackboardRead");

        var removed = GraphBlackboard.Remove(updated, input.Id);
        Assert.Equal([other, retained, shader, output], removed.Nodes);
        Assert.Equal(graph.Connections[^1], Assert.Single(removed.Connections));
        Assert.Empty(GraphCompiler.Validate(removed));
    }

    [Fact]
    public void MissingOrIncompatibleDeclarationsRemainDiagnosableInsteadOfBindingByName()
    {
        var input = Subgraphs.Port(true, "强度", "Number", 0, 0);
        var read = GraphBlackboard.Read(input, 0, 100);
        var draw = NodeCatalog.Create("Draw", 250, 0);
        var output = Subgraphs.Port(false, "输出", "Layer", 500, 0);
        var replacement = input with { Id = Guid.NewGuid() };
        NodeGraph graph = new([replacement, read, draw, output],
            [new(read.Id, "value", draw.Id, "energy"), new(draw.Id, "layer", output.Id, "value")]);
        Assert.Contains(read.Id, GraphCompiler.Inspect(graph).InvalidNodes);
        Assert.Throws<InvalidDataException>(() => EffectGraphs.Compile<object>(new(Guid.NewGuid(), "缺少声明", graph), []));

        var copied = read.RemapBlackboardInput(new Dictionary<Guid, Guid> { [input.Id] = replacement.Id });
        Assert.Equal(input.Id, read.BlackboardInputId);
        Assert.Equal(replacement.Id, copied.BlackboardInputId);
        Assert.Empty(GraphCompiler.Validate(graph with { Nodes = [replacement, copied, draw, output] }));
        var changed = Subgraphs.Port(true, "强度", "Audio", 0, 0) with { Id = input.Id };
        var retyped = GraphBlackboard.Refresh(graph with { Nodes = [changed, read, draw, output] });
        Assert.Equal("Audio", retyped.Nodes[1].Ports[0].Type);
        Assert.Contains(graph.Connections[0], GraphCompiler.Inspect(retyped).InvalidConnections);
        Assert.Throws<InvalidDataException>(() => EffectGraphs.Compile<object>(new(Guid.NewGuid(), "类型变化", retyped), []));
    }

    [Theory]
    [InlineData("Audio", "DualSpectrum", "audio")]
    [InlineData("Notes", "Notes", "notes")]
    [InlineData("Layer", "Transform", "input")]
    public void NestedResourceReadsKeepTheRootBindingIdentity(string type, string kind, string port)
    {
        var input = Subgraphs.Port(true, "来源", type, 0, 0);
        var inner = Subgraphs.Port(true, "内部来源", type, 0, 0);
        var read = GraphBlackboard.Read(inner, 0, 100);
        var pass = Subgraphs.Port(false, "传递", type, 300, 0);
        GraphAsset child = new(Guid.NewGuid(), "子图", new([inner, read, pass], [new(read.Id, "value", pass.Id, "value")]));
        var instance = Subgraphs.Instance(child, 300, 0);
        var consumer = NodeCatalog.Create(kind, 600, 0);
        var output = Subgraphs.Port(false, "输出", "Layer", 1200, 0);
        var source = GraphBlackboard.Read(input, 0, 100);
        var nodes = new List<VisualNode> { input, source, instance, consumer, output };
        var edges = new List<Connection>
        {
            new(source.Id, "value", instance.Id, inner.Id.ToString("N")),
            new(instance.Id, pass.Id.ToString("N"), consumer.Id, port)
        };
        var last = consumer;
        if (type == "Audio")
        {
            last = NodeCatalog.Create("Bars", 900, 0);
            nodes.Add(last);
            edges.Add(new(consumer.Id, "series", last.Id, "series"));
        }
        edges.Add(new(last.Id, "layer", output.Id, "value"));
        var program = EffectGraphs.Compile<object>(new(Guid.NewGuid(), "生成图", new([.. nodes], [.. edges])), [child]);
        Assert.Equal(input.Id, program.InputNode(consumer, port)!.Id);
    }

    [Fact]
    public async Task ExtractedReadersShareAnInputAndRespectDefaultsOverridesAndWiresPerInstance()
    {
        var input = Subgraphs.Port(true, "间距", "Number", 0, 0, 3);
        var read = GraphBlackboard.Read(input, 0, 100);
        var sum = NodeCatalog.Create("Math", 300, 0);
        var result = NodeCatalog.Create("Number", 600, 0);
        NodeGraph graph = new([input, read, sum, result],
        [
            new(input.Id, "value", sum.Id, "a"), new(read.Id, "value", sum.Id, "b"),
            new(sum.Id, "value", result.Id, "value")
        ]);
        var (child, parent, instance) = SubgraphExtraction.Extract(graph, new HashSet<Guid> { read.Id, sum.Id }, "双倍");
        Assert.Empty(GraphCompiler.Validate(child.Graph));
        Assert.Equal(2, instance.Ports.Length);
        Assert.Single(parent.Connections, edge => edge.From == input.Id);
        var port = Assert.Single(instance.Ports, item => !item.IsOutput).Id;
        var output = Assert.Single(instance.Ports, item => item.IsOutput).Id;
        var right = NodeInputs.WithValue(Subgraphs.Instance(child, 0, 200), port, "7");
        var total = NodeCatalog.Create("Math", 650, 0);
        var source = NodeInputs.WithValue(NodeCatalog.Create("Number", 0, 400), "value", "11");
        NodeGraph root = new([instance, right, total, source],
            [new(instance.Id, output, total.Id, "a"), new(right.Id, output, total.Id, "b")]);
        var program = new FlowProgram<object>(Subgraphs.Expand(root, [child]), total.Id);
        Assert.Equal(20d, await program.EvaluateAsync(new(0, new(60)), 1, "value"));
        var wired = root with { Connections = [.. root.Connections, new(source.Id, "value", right.Id, port)] };
        var connected = new FlowProgram<object>(Subgraphs.Expand(wired, [child]), total.Id);
        Assert.Equal(28d, await connected.EvaluateAsync(new(0, new(60)), 1, "value"));
    }
}
