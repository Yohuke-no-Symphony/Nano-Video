using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Graph.Tests;

public sealed class VectorGraphTests
{
    [Fact]
    public void ScriptDragAppliesDeclaredRangeToBothComponents()
    {
        var code = NodeCatalog.Create("Code", 0, 0) with
        {
            Ports = [new("point", "坐标", "Vector2", false) { Minimum = -2, Maximum = 5 }]
        };
        Assert.Equal(-2, NodeInputs.ClampDrag(code, "point.X", -3));
        Assert.Equal(5, NodeInputs.ClampDrag(code, "point.Y", 7));
        Assert.Equal(.125, NodeInputs.ClampDrag(code, "point.X", .125));
    }

    [Fact]
    public void TransformHasOnePositionPortThatAcceptsLegacyAxisConnections()
    {
        var transform = NodeCatalog.Create("Transform", 0, 0);
        var time = NodeCatalog.Create("Time", 0, 0);
        Assert.Contains(transform.Ports, port => port.Id == "position" && port.Type == "Vector2");
        var graph = new NodeGraph([time, transform], [new(time.Id, "seconds", transform.Id, "x")]);
        Assert.Empty(GraphCompiler.Validate(graph));
    }

    [Fact]
    public async Task WholeAndAxisSocketsShareOneValueAndVariablesCheckTheirType()
    {
        var make = NodeCatalog.Create("CombineVector2", 0, 0) with { Settings = new() { ["x"] = "13", ["y"] = "-1.25" } };
        var write = NodeInputs.WithVariableType(NodeCatalog.Create("SetVariable", 0, 0), "Vector2");
        var read = NodeInputs.WithVariableType(NodeCatalog.Create("GetVariable", 0, 0), "Vector2");
        var split = NodeCatalog.Create("SplitVector2", 0, 0);
        var number = NodeCatalog.Create("Number", 0, 0);
        var graph = new NodeGraph([make, write, read, split, number],
        [
            new(make.Id, "value", write.Id, "value"),
            new(read.Id, "value", split.Id, "value"),
            new(read.Id, "value.X", number.Id, "value")
        ]);
        Assert.Empty(GraphCompiler.Validate(graph));
        Assert.Equal(new Vector2(13, -1.25), await Evaluate(graph, read));
        Assert.Equal(13d, await Evaluate(graph, number));
        Assert.Equal(-1.25d, await Evaluate(graph, split, "y"));
        var mismatch = new NodeGraph([write, NodeInputs.WithVariableType(read, "Number")], []);
        Assert.NotEmpty(GraphCompiler.Validate(mismatch));
        Assert.Throws<InvalidDataException>(() => new FlowProgram<object>(mismatch, read.Id));
    }

    [Fact]
    public async Task TripleVariablesAndScriptLiteralsKeepZAndRejectMismatches()
    {
        var write = NodeInputs.WithVariableType(NodeCatalog.Create("SetVariable", 0, 0), "Vector3");
        var read = NodeInputs.WithVariableType(NodeCatalog.Create("GetVariable", 0, 0), "Vector3");
        var split = NodeCatalog.Create("SplitVector3", 0, 0);
        write = NodeInputs.WithChannels(write, "value", "2,-1,6.25");
        var graph = new NodeGraph([write, read, split], [new(read.Id, "value", split.Id, "value")]);
        Assert.Empty(GraphCompiler.Validate(graph));
        Assert.Equal(6.25, await Evaluate(graph, split, "z"));
        Assert.Equal(new PropertyValue(2, -1, 6.25), await Evaluate(graph, read));
        Assert.NotEmpty(GraphCompiler.Validate(new([write, NodeInputs.WithVariableType(read, "Vector2")], [])));
        var port = new NodePort("point", "Point", "Vector3", false)
        {
            ExtendedDefaultValue = new(1, 2, 3), Minimum = -2, Maximum = 5
        };
        var script = NodeCatalog.Create("Code", 0, 0) with { Ports = [port] };
        Assert.True(NodeInputs.SupportsChannels(script, port));
        Assert.Equal(new PropertyValue(1, 2, 3), NodeInputs.Channels(script, port));
        Assert.Throws<InvalidDataException>(() => NodeInputs.WithChannels(script, port.Id, "1,2"));
        Assert.Throws<InvalidDataException>(() => NodeInputs.WithChannels(script, port.Id, "1,2,6"));
        var literal = NodeInputs.WithChannels(script, port.Id, "-1.25,2,4");
        Assert.Equal(new PropertyValue(-1.25, 2, 4), NodeInputs.Channels(literal, port));
    }

    [Fact]
    public async Task ConnectingOneAxisPreservesOtherLiteralAndForbidsDuplicateWrites()
    {
        var make = NodeCatalog.Create("CombineVector2", 0, 0) with { Settings = new() { ["x"] = "22" } };
        var split = NodeInputs.WithVector(NodeCatalog.Create("SplitVector2", 0, 0), "value", new(14, 6));
        var graph = new NodeGraph([make, split], [new(make.Id, "value.X", split.Id, "value.X")]);
        Assert.Equal(22d, await Evaluate(graph, split, "x"));
        Assert.Equal(6d, await Evaluate(graph, split, "y"));
        Assert.Equal(14d, await Evaluate(graph with { Connections = [] }, split, "x"));
        var both = graph with { Connections = [.. graph.Connections, new(make.Id, "value", split.Id, "value")] };
        Assert.Equal(2, GraphCompiler.Inspect(both).InvalidConnections.Count);
        Assert.Throws<InvalidDataException>(() => new FlowProgram<object>(both, split.Id));
    }

    [Fact]
    public async Task SubgraphCombinesConnectedAndDefaultAxesThroughBlackboardAndExtraction()
    {
        var input = Subgraphs.Port(true, "位置", "Vector2", 0, 0, new Vector2(3, 9));
        var reader = GraphBlackboard.Read(input, 0, 0);
        var output = Subgraphs.Port(false, "结果", "Vector2", 0, 0);
        var child = new GraphAsset(Guid.NewGuid(), "图", new([input, reader, output],
        [
            new(reader.Id, "value.Y", output.Id, "value.X"),
            new(reader.Id, "value.X", output.Id, "value.Y")
        ]));
        var port = input.Id.ToString("N");
        var instance = NodeInputs.WithValue(Subgraphs.Instance(child, 0, 0), port + ".Y", "11");
        var number = NodeCatalog.Create("Number", 0, 0) with { Settings = new() { ["value"] = "14" } };
        var result = NodeCatalog.Create("Number", 0, 0);
        var graph = new NodeGraph([number, instance, result],
        [
            new(number.Id, "value", instance.Id, port + ".X"),
            new(instance.Id, output.Id.ToString("N") + ".X", result.Id, "value")
        ]);
        Assert.Equal(11d, await Evaluate(Subgraphs.Expand(graph, [child]), result));
        var (asset, parent, _) = SubgraphExtraction.Extract(graph, new HashSet<Guid> { instance.Id }, "嵌套");
        Assert.Equal(11d, await Evaluate(Subgraphs.Expand(parent, [asset, child]), result));
        var fromX = graph with { Connections = [graph.Connections[1] with { Output = output.Id.ToString("N") + ".Y" }] };
        Assert.Equal(3d, await Evaluate(Subgraphs.Expand(fromX, [child]), result));
        var connected = graph with { Connections = [graph.Connections[0], fromX.Connections[0]] };
        Assert.Equal(14d, await Evaluate(Subgraphs.Expand(connected, [child]), result));
    }

    [Fact]
    public void UpgradeIsIdempotentAndDoesNotInferCustomVectors()
    {
        NodePort[] legacy = [new("scaleX", "x", "Number", false), new("scaleY", "y", "Number", false)];
        var transform = NodeCatalog.Create("Transform", 0, 0) with { Ports = legacy, Settings = new() { ["scaleY"] = "-2" } };
        var custom = NodeCatalog.Create("Code", 0, 0) with { Ports = legacy };
        var graph = VectorPorts.Upgrade(new([transform, custom], []));
        Assert.Same(graph, VectorPorts.Upgrade(graph));
        Assert.Same(custom, graph.Nodes[1]);
        Assert.Equal(new Vector2(1, -2), NodeInputs.Vector(graph.Nodes[0], "scale"));
    }

    private static async Task<object?> Evaluate(NodeGraph graph, VisualNode sink, string output = "value") =>
        await new FlowProgram<object>(graph, sink.Id).EvaluateAsync(new(0, new(60)), 1, output);
}
