using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpGraphTests
{
    private static readonly object project = new { kind = "project" };

    [AvaloniaFact]
    public async Task CreateConnectReplaceDisconnectOnlyOneEdgeAndReopen()
    {
        var graph = EffectGraphs.Create(GraphKind.Filter, "Filter");
        var graphId = graph.Id;
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Edges") with { Graphs = [graph] });
        var catalog = await app.InvokeAsync("list_node_types", new { graphId });
        Assert.Contains(catalog.GetProperty("types").EnumerateArray(), row => row.GetProperty("kind").GetString() == "Number");
        var inserted = await app.ApplyAsync([
            new { op = "node_add", graphId, kind = "Number", tempId = "one", values = new { value = 3.5 } },
            new { op = "node_add", graphId, kind = "Number", tempId = "two" },
            new { op = "node_add", graphId, kind = "Math", tempId = "sum" },
            new { op = "node_update", graphId, nodeId = "two", label = "Other", x = 42 },
            new { op = "edge_connect", graphId, from = "one", output = "value", to = "sum", input = "a" },
            new { op = "edge_connect", graphId, from = "one", output = "value", to = "sum", input = "b" }
        ], project);
        var ids = inserted.GetProperty("tempIds");
        var one = ids.GetProperty("one").GetGuid();
        var two = ids.GetProperty("two").GetGuid();
        var sum = ids.GetProperty("sum").GetGuid();
        NodeGraph Current() => app.Studio.Document.Graphs.Single().Graph;
        var original = Current();
        Assert.Equal(3.5, NodeInputs.Value(original.Nodes.Single(n => n.Id == one), "value"));
        Assert.Equal(3, original.Connections.Length);
        var possibilities = await app.InvokeAsync("list_connection_targets", new { graphId, nodeId = two, port = "value" });
        Assert.Contains(possibilities.GetProperty("targets").EnumerateArray(), t => t.GetProperty("nodeId").GetGuid() == sum &&
            t.GetProperty("port").GetString() == "a" && t.GetProperty("requiresReplace").GetBoolean());
        var error = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_update", graphId, nodeId = two, label = "discarded" },
            new { op = "edge_connect", graphId, from = two, output = "value", to = sum, input = "a" }], project));
        Assert.Equal("port_occupied", error.Code);
        Assert.Same(original, Current());
        var replaced = await app.ApplyAsync([
            new { op = "edge_connect", graphId, from = two, output = "value", to = sum, input = "a", replace = true,
                expected = new { from = one, output = "value", to = sum, input = "a" } }
        ], project);
        Assert.Contains(new Connection(one, "value", sum, "b"), Current().Connections);
        await app.ApplyAsync([new { op = "edge_disconnect", graphId, from = two, output = "value", to = sum, input = "a" }], project);
        Assert.Single(Current().Connections, wire => wire.From == one);
        Assert.DoesNotContain(Current().Connections, wire => wire.From == two);
        var history = await app.InvokeAsync("get_history", new { scope = project });
        await app.InvokeAsync("undo", new { scope = project, expectedEditId = history.GetProperty("undo").GetProperty("editId").GetGuid() });
        Assert.Contains(new Connection(two, "value", sum, "a"), Current().Connections);
        await app.InvokeAsync("undo", new { scope = project, expectedEditId = replaced.GetProperty("editId").GetGuid() });
        Assert.Equal(2, Current().Connections.Count(edge => edge.From == one));
        await app.ApplyAsync([new { op = "node_remove", graphId, nodeId = two }], project);
        await app.Studio.SaveProjectAsync();
        var reopened = ProjectStore.Open(app.Studio.File!.Path);
        Assert.DoesNotContain(reopened.Document.Graphs.Single().Graph.Nodes, node => node.Id == two);
        Assert.Equal(3, reopened.Document.Graphs.Single().Graph.Connections.Length);
    }

    [AvaloniaFact]
    public async Task CompositingGraphOffersTypedColorPortsAndRejectsConnectedOverrides()
    {
        var asset = EffectGraphs.Create(GraphKind.Filter, "Mix");
        var graphId = asset.Id;
        var input = GraphModes.Input("Tint", "Vector4", 0, 0);
        var output = GraphModes.Output("Result", "Vector4", 0, 0);
        var child = new GraphAsset(Guid.NewGuid(), "Pass", new([input, output], [new(input.Id, "value", output.Id, "value")]));
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Colors") with { Graphs = [asset, child] });
        var catalog = await app.InvokeAsync("list_node_types", new { graphId });
        Assert.Contains(catalog.GetProperty("types").EnumerateArray(), row => row.GetProperty("kind").GetString() == "CombineColor");
        var port = input.Id.ToString("N");
        var values = new Dictionary<string, double[]> { [port] = [1, 0, .25, 1] };
        var response = await app.ApplyAsync([
            new { op = "node_add", graphId, kind = "GraphInput", label = "Color", portType = "Vector4", tempId = "color",
                defaultValue = new[] { 0, .5, 1, 1 } },
            new { op = "node_add", graphId, kind = "Subgraph", definitionId = child.Id, tempId = "pass", values },
            new { op = "edge_connect", graphId, from = "color", output = "value", to = "pass", input = port }
        ], project);
        var id = response.GetProperty("tempIds").GetProperty("pass").GetGuid();
        var graph = app.Studio.Document.Graphs.Single(g => g.Id == graphId);
        var instance = graph.Graph.Nodes.Single(n => n.Id == id);
        Assert.Equal(new PropertyValue(1, 0, .25, 1), NodeInputs.Channels(instance, instance.Ports.Single(p => p.Id == port)));
        var color = graph.Graph.Nodes.Single(n => n.Label == "Color");
        Assert.True(GraphInputDefaults.TryGet(color, out var initial));
        Assert.Equal(new PropertyValue(0, .5, 1, 1), initial);
        var blocked = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_update", graphId, nodeId = id, values }
        ], project));
        Assert.Equal("port_occupied", blocked.Code);
    }

    [AvaloniaFact]
    public async Task RejectsCyclesReadOnlyPresetsAndInlineCode()
    {
        var asset = EffectGraphs.Create(GraphKind.Filter, "Working");
        var graphId = asset.Id;
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Cycles") with { Graphs = [asset] });
        var before = app.Studio.Document;
        var cycle = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_add", graphId, kind = "Number", tempId = "a" },
            new { op = "node_add", graphId, kind = "Number", tempId = "b" },
            new { op = "edge_connect", graphId, from = "a", output = "value", to = "b", input = "value" },
            new { op = "edge_connect", graphId, from = "b", output = "value", to = "a", input = "value" }
        ], project));
        Assert.Equal("graph_cycle", cycle.Code);
        var preset = TransitionPresets.All[0].Id;
        var diagram = await app.InvokeAsync("get_graph", new { graphId = preset });
        Assert.True(diagram.GetProperty("readOnly").GetBoolean());
        var readOnly = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_add", graphId = preset, kind = "Number" }], project));
        Assert.Equal("read_only", readOnly.Code);
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([new { op = "node_add", graphId, kind = "Code" }], project));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([new { op = "node_add", graphId, kind = "Number",
            source = "return 0;" }], project));
        Assert.Same(before, app.Studio.Document);
        Assert.Null(app.Studio.Edits.Peek(null, true));
    }
}
