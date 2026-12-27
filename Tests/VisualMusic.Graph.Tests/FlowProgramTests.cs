using VisualMusic.Core.Graph;

namespace VisualMusic.Graph.Tests;

public sealed class FlowProgramTests
{
    [Fact]
    public async Task ForUsesIndexAndAccumulatorAndResetsOnEachEvaluation()
    {
        var input = Node("LoopInput");
        var add = Node("Math");
        var loop = Node("For", ("count", "5"), ("initial", "2"));
        var time = Node("Time");
        NodeGraph graph = new([loop, input, add, time],
        [
            new(input.Id, "index", add.Id, "a"),
            new(input.Id, "accumulator", add.Id, "b"),
            new(add.Id, "value", loop.Id, "next"),
            new(time.Id, "frame", loop.Id, "count")
        ]);
        var program = new FlowProgram<object>(graph, loop.Id);
        var values = await Task.WhenAll(new[] { 5, 0, 2, 5 }.Select(index =>
            program.EvaluateAsync(new(index, new(60)), 1, "value").AsTask()));
        Assert.Equal([12d, 2d, 3d, 12d], values.Cast<double>());
        var broken = graph with { Connections = [.. graph.Connections, new(input.Id, "index", loop.Id, "initial")] };
        Assert.Throws<InvalidDataException>(() => new FlowProgram<object>(broken, loop.Id));
    }

    [Fact]
    public async Task NestedLoopsResolveTheMatchingOuterScopeThroughANamedVariable()
    {
        var outer = Node("For", ("Name", "外层"), ("count", "4"));
        var outerInput = Node("LoopInput", ("Name", "外层"));
        var inner = Node("For", ("Name", "内层"), ("count", "2"));
        var innerInput = Node("LoopInput", ("Name", "内层"));
        var write = Node("SetVariable", ("Name", "序号"));
        var read = Node("GetVariable", ("Name", "序号"));
        var add = Node("Math");
        NodeGraph graph = new([outer, inner, read, outerInput, innerInput, add, write],
        [
            new(outerInput.Id, "index", write.Id, "value"),
            new(read.Id, "value", add.Id, "a"),
            new(innerInput.Id, "accumulator", add.Id, "b"),
            new(outerInput.Id, "accumulator", inner.Id, "initial"),
            new(add.Id, "value", inner.Id, "next"),
            new(inner.Id, "value", outer.Id, "next")
        ]);
        Assert.Equal(12, await Evaluate(graph, outer));
        Assert.DoesNotContain(graph.Connections, edge => edge.From == write.Id);
    }

    [Fact]
    public async Task InnerBodyUsingOnlyOuterIndexKeepsOuterContextAcrossItsIterations()
    {
        var outer = Node("For", ("Name", "行"), ("count", "4"));
        var outerInput = Node("LoopInput", ("Name", "行"));
        var inner = Node("For", ("Name", "列"), ("count", "3"));
        var read = Node("Code");
        var sum = Node("Math");
        NodeGraph graph = new([sum, inner, outer, outerInput, read],
        [
            new(outerInput.Id, "index", read.Id, "energy"),
            new(read.Id, "value", inner.Id, "next"),
            new(inner.Id, "value", sum.Id, "a"),
            new(outerInput.Id, "accumulator", sum.Id, "b"),
            new(sum.Id, "value", outer.Id, "next")
        ]);
        var program = new FlowProgram<object>(graph, outer.Id);
        var seen = new List<double>();
        var value = await program.EvaluateAsync(new(0, new(60)), 1, "value", step =>
        {
            var index = step.Number("energy");
            seen.Add(index);
            step.Set("value", index + 1);
            return ValueTask.CompletedTask;
        });
        Assert.Equal(10d, value);
        Assert.Equal([0d, 1d, 2d, 3d], seen);
    }

    [Fact]
    public async Task UnconnectedNameErrorsRemainVisibleWithoutBlockingAnIndependentOutput()
    {
        var unused = Node("GetVariable", ("Name", "未设置"));
        var write = Node("SetVariable", ("Name", " 位置 "));
        var duplicate = Node("SetVariable", ("Name", "位置"));
        var read = Node("GetVariable", ("Name", "位置"));
        var number = Node("Number", ("value", "17"));
        NodeGraph graph = new([unused, write, duplicate, read, number, Node("Draw")], []);
        Assert.Equal(2, GraphCompiler.Inspect(graph).Errors.Count);
        Assert.Equal(17d, await Evaluate(graph, number));
        Assert.Throws<InvalidDataException>(() => new FlowProgram<object>(graph, read.Id));
        Assert.Throws<InvalidDataException>(() => new FlowProgram<object>(graph, unused.Id));
        var independent = graph with { Nodes = [write, read, duplicate with { Settings = new() { ["Name"] = "大小" } }] };
        Assert.Equal(0d, await Evaluate(independent, read));
    }

    [Fact]
    public async Task FrameClockFeedsBranchWithoutEvaluatingRejectedPath()
    {
        var time = Node("Time");
        var compare = Node("Compare", ("Operation", "GreaterOrEqual"), ("b", "0.5"));
        var branch = Node("Branch");
        var bad = Node("Math", ("Operation", "Divide"), ("a", "1"), ("b", "0"));
        NodeGraph graph = new([time, compare, branch, bad],
        [
            new(time.Id, "progress", compare.Id, "a"),
            new(compare.Id, "value", branch.Id, "condition"),
            new(time.Id, "seconds", branch.Id, "true"),
            new(bad.Id, "value", branch.Id, "false")
        ]);
        var program = new FlowProgram<object>(graph, branch.Id);
        Assert.Equal(1.5d, await program.EvaluateAsync(new(45, new(30)), 3, "value"));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            program.EvaluateAsync(new(44, new(30)), 3, "value").AsTask());
    }

    [Fact]
    public async Task LongLoopCanBeCancelledDuringExecution()
    {
        var loop = Node("For", ("count", "1000000000"));
        var input = Node("LoopInput");
        var step = Node("Code");
        NodeGraph graph = new([input, loop, step],
        [
            new(input.Id, "index", step.Id, "energy"),
            new(step.Id, "value", loop.Id, "next")
        ]);
        var program = new FlowProgram<object>(graph, loop.Id);
        using var stop = new CancellationTokenSource();
        var iterations = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            program.EvaluateAsync(new(0, new(60)), 1, "value", node =>
            {
                node.Set("value", node.Number("energy"));
                if (++iterations == 10)
                {
                    stop.Cancel();
                }
                return ValueTask.CompletedTask;
            }, token: stop.Token).AsTask());
        Assert.Equal(10, iterations);
    }

    [Fact]
    public void NamedVariableDependenciesCannotIntroduceInvisibleCycles()
    {
        var write = Node("SetVariable");
        var read = Node("GetVariable");
        var wire = new Connection(read.Id, "value", write.Id, "value");
        var cycle = GraphCompiler.Inspect(new([read, write], [wire]));
        Assert.Contains("循环依赖", Assert.Single(cycle.Errors));
        Assert.Equal(wire, Assert.Single(cycle.InvalidConnections));
        Assert.NotEmpty(GraphCompiler.Validate(new([read], [])));
        Assert.NotEmpty(GraphCompiler.Validate(new([write, Node("SetVariable")], [])));
    }

    [Theory]
    [InlineData("Linear", .25)]
    [InlineData("SmoothStep", .15625)]
    [InlineData("SmootherStep", .103515625)]
    [InlineData("EaseIn", .0625)]
    [InlineData("EaseOut", .4375)]
    [InlineData("EaseInOut", .125)]
    public async Task MapsDescendingIntervalsWithEasing(string curve, double weight)
    {
        var mapping = Node("Remap", ("Operation", curve), ("value", "8"), ("inMin", "10"), ("inMax", "2"),
            ("outMin", "100"), ("outMax", "200"));
        Assert.Equal(100 + weight * 100, await Evaluate(new([mapping], []), mapping), 10);
    }

    [Fact]
    public async Task InlineValuesSupportPrecisionClampAndLegacyDefaults()
    {
        var mapping = Node("Remap", ("value", "-1.125"));
        Assert.Equal(0, await Evaluate(new([mapping], []), mapping));
        var unbounded = NodeInputs.WithValue(mapping, "clamp", "0");
        Assert.Equal(-1.125, await Evaluate(new([unbounded], []), unbounded));
        Assert.Throws<InvalidDataException>(() => NodeInputs.WithValue(mapping, "value", "NaN"));
        Assert.Equal("1", NodeInputs.Text(Node("Bars"), "energy"));
        Assert.Equal("1", NodeInputs.Text(Node("Shader"), "motion"));
        Assert.Equal("83", NodeInputs.Text(Node("Lanes"), "arc"));
        Assert.Empty(NodeInputs.Text(Node("Transform"), "pivotX"));
        Assert.Empty(NodeInputs.Text(Node("Code"), "energy"));
        var sine = Node("Math", ("Operation", "Sin"), ("a", "1.5707963267948966"));
        var modulo = Node("Math", ("Operation", "Modulo"), ("a", "8.375"), ("b", "2.5"));
        Assert.Equal(1, await Evaluate(new([sine], []), sine), 12);
        Assert.Equal(.875, await Evaluate(new([modulo], []), modulo));
        var map = Node("Map", ("energy", "0.125")) with { Gain = 4 };
        Assert.Equal(.5, await Evaluate(new([map], []), map));
    }

    private static VisualNode Node(string kind, params (string Key, string Value)[] settings) =>
        NodeCatalog.Create(kind, 0, 0) with { Settings = settings.ToDictionary(pair => pair.Key, pair => pair.Value) };

    private static async Task<double> Evaluate(NodeGraph graph, VisualNode node)
    {
        var program = new FlowProgram<object>(graph, node.Id);
        return Assert.IsType<double>(await program.EvaluateAsync(new(0, new(60)), 1, "value"));
    }
}
