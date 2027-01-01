using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpGraphModeTests
{
    private static readonly object project = new { kind = "project" };

    [AvaloniaFact]
    public async Task OrdinaryGraphReferencesAreDiscoverableAndCyclesFailAtomically()
    {
        var parent = EffectGraphs.Create(GraphKind.Generator, "Scene");
        var filter = EffectGraphs.Create(GraphKind.Filter, "Effect");
        var events = EffectGraphs.Create(GraphKind.Script, "Events");
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("References") with
        {
            Graphs = [parent, filter, events]
        });
        var graphId = parent.Id;
        var catalog = await app.InvokeAsync("list_node_types", new { graphId });
        var available = catalog.GetProperty("types").EnumerateArray().Where(row =>
            row.GetProperty("kind").GetString() == "Subgraph").ToArray();
        Assert.Equal(filter.Id, Assert.Single(available).GetProperty("definitionId").GetGuid());
        var source = parent.Graph.Nodes.Single(node => node.Kind == "Particles");
        var sink = parent.Graph.Nodes.Single(node => node.Kind == "GraphOutput");
        var input = filter.Graph.Nodes.Single(node => node.Kind == "GraphInput");
        var output = filter.Graph.Nodes.Single(node => node.Kind == "GraphOutput");
        await app.ApplyAsync([
            new { op = "node_add", graphId, kind = "Subgraph", definitionId = filter.Id, tempId = "call" },
            new { op = "edge_disconnect", graphId, from = source.Id, output = "layer", to = sink.Id, input = "value" },
            new { op = "edge_connect", graphId, from = source.Id, output = "layer", to = "call", input = input.Id.ToString("N") },
            new { op = "edge_connect", graphId, from = "call", output = output.Id.ToString("N"), to = sink.Id, input = "value" },
            new { op = "node_add", graphId, kind = "GraphOutput", portType = "Number", label = "Energy" }
        ], project);
        var before = app.Studio.Document;
        var referenced = before.Graphs.Single(graph => graph.Id == graphId);
        Assert.Contains(referenced.Graph.Nodes, node => node.GraphId == filter.Id);
        Assert.True(referenced.HasTimelineOutput);
        var cycle = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_add", graphId = filter.Id, kind = "Subgraph", definitionId = parent.Id }
        ], project));
        Assert.Equal("graph_cycle", cycle.Code);
        var denied = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_add", graphId, kind = "Subgraph", definitionId = events.Id }
        ], project));
        Assert.Equal("invalid_reference", denied.Code);
        Assert.Equal(before, app.Studio.Document);
    }

    [AvaloniaTheory]
    [InlineData("property", "Vector3", 3)]
    [InlineData("script", "Vector4", 4)]
    public async Task LogicGraphExposedChannelsDriveOneComponentAndValidateTheirWidth(string kind, string type, int width)
    {
        await using var app = new McpStudioFixture();
        var initial = Enumerable.Range(1, width).ToArray();
        var updated = Enumerable.Range(11, width).ToArray();
        var created = await app.ApplyAsync([
            new { op = "graph_add", name = "Controls", kind, tempId = "graph" },
            new { op = "node_add", graphId = "graph", kind = "GraphInput", portType = type, label = "Channels",
                defaultValue = initial, tempId = "source" },
            new { op = "node_add", graphId = "graph", kind = "GraphOutput", portType = type, label = "Signal", tempId = "sink" },
            new { op = "edge_connect", graphId = "graph", from = "source", output = "value", to = "sink", input = "value" }
        ], project);
        var ids = created.GetProperty("tempIds");
        var source = ids.GetProperty("source").GetGuid().ToString("N");
        var output = ids.GetProperty("sink").GetGuid().ToString("N");
        var graphId = ids.GetProperty("graph").GetGuid();
        var edits = await app.ApplyAsync([
            new { op = "track_add", name = "Objects", tempId = "track" },
            new { op = "clip_insert", kind = "shape", trackId = "track", start = new { frame = 0 }, duration = new { seconds = 1 }, tempId = "host" },
            new { op = "component_attach", hostId = "host", graphId, tempId = "driver" },
            new { op = "property_set", objectId = "driver", field = source, value = updated },
            new { op = "binding_set", objectId = "host", field = "Rotation", controllerId = "driver", output, channel = width - 1 }
        ]);
        var host = edits.GetProperty("tempIds").GetProperty("host").GetGuid();
        var driver = edits.GetProperty("tempIds").GetProperty("driver").GetGuid();
        var clip = app.Studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == host);
        Assert.Equal(width, Assert.Single(clip.Effects).ExtendedParameters![source].Count);
        var query = await app.InvokeAsync("get_properties", new
        {
            app.Studio.Document.TimelineId, objectId = driver, field = source
        });
        Assert.Equal(updated, query.GetProperty("properties")[0].GetProperty("manual").EnumerateArray().Select(value => value.GetInt32()));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "binding_set", objectId = host, field = "Rotation", controllerId = driver, output, channel = width }
        ]));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "property_set", objectId = driver, field = source, value = new[] { 1, 2 } }
        ]));
    }

    [AvaloniaFact]
    public async Task VfxPresetsAreReadOnlyAndCopiesRetainInputIdsAndIndependentInstanceValues()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var timelineId = studio.Document.TimelineId;
        var presets = await app.InvokeAsync("list_graphs", new { kind = "vfx" });
        var preset = presets.GetProperty("graphs")[0];
        Assert.True(preset.GetProperty("readOnly").GetBoolean());
        var original = preset.GetProperty("graphId").GetGuid();
        var diagram = await app.InvokeAsync("get_graph", new { graphId = original });
        var number = diagram.GetProperty("inputs").EnumerateArray().First(row =>
            row.GetProperty("port").GetProperty("type").GetString() == "Number");
        var key = number.GetProperty("nodeId").GetGuid().ToString("N");
        var denied = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_update", graphId = original, nodeId = key, defaultValue = 24 }], project));
        Assert.Equal("read_only", denied.Code);
        var added = await app.ApplyAsync([
            new { op = "graph_add", sourceGraphId = original, name = "Local particles", tempId = "copy" },
            new { op = "node_update", graphId = "copy", nodeId = key, defaultValue = 24 }
        ], project);
        var copy = added.GetProperty("tempIds").GetProperty("copy").GetGuid();
        Assert.NotEqual(original, copy);
        var graph = studio.Document.Graphs.Single(asset => asset.Id == copy);
        Assert.Equal(GraphKind.Vfx, graph.Kind);
        Assert.Equal(24, graph.Graph.Nodes.Single(n => n.Id.ToString("N") == key).Ports[0].DefaultValue);
        var edits = await app.ApplyAsync([
            new { op = "track_add", name = "Particles", tempId = "track" },
            new { op = "clip_empty_add", trackId = "track", start = new { seconds = 0 }, duration = new { seconds = 2 }, tempId = "host" },
            new { op = "component_attach", hostId = "host", graphId = original, tempId = "first" },
            new { op = "effect_attach", hostId = "host", graphId = copy, tempId = "second" },
            new { op = "property_set", objectId = "first", field = key, value = 42 },
            new { op = "component_set", hostId = "host", componentId = "first", local = false }
        ]);
        var ids = edits.GetProperty("tempIds");
        var host = ids.GetProperty("host").GetGuid();
        var first = ids.GetProperty("first").GetGuid();
        var second = ids.GetProperty("second").GetGuid();
        Assert.Equal(42, await Value(first));
        Assert.Equal(24, await Value(second));
        var usages = await app.InvokeAsync("list_references", new { graphId = original });
        Assert.Contains(usages.GetProperty("references").EnumerateArray(), row => row.GetProperty("objectId").GetGuid() == first);
        await app.ApplyAsync([new { op = "component_rebind", hostId = host, componentId = first, graphId = copy }]);
        Assert.Equal(42, await Value(first));
        await studio.SaveProjectAsync();
        var reopened = ProjectStore.Open(studio.File!.Path);
        var layer = reopened.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == host);
        Assert.All(layer.Effects, instance => Assert.Equal(copy, instance.GraphId));
        Assert.False(layer.Effects[0].Local);
        Assert.Equal(42, layer.Effects[0].Parameters[key]);
        Assert.False(layer.Effects[1].Parameters.ContainsKey(key));

        async Task<double> Value(Guid id)
        {
            var query = await app.InvokeAsync("get_properties", new { timelineId, objectId = id, field = key });
            return query.GetProperty("properties")[0].GetProperty("manual").GetDouble();
        }
    }

    [AvaloniaFact]
    public async Task GraphModesOfferOnlyCompatibleNodesAndSupportShaderSubgraphsVectorsAndStageFiltering()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var timelineId = studio.Document.TimelineId;
        var added = await app.ApplyAsync([
            new { op = "graph_add", name = "Driver", kind = "property", tempId = "property" },
            new { op = "graph_add", name = "Emitter", kind = "script", tempId = "events" },
            new { op = "graph_add", name = "Spark", kind = "vfx", tempId = "vfx" },
            new { op = "graph_add", name = "Tint", kind = "shader", tempId = "shader" },
            new { op = "node_add", graphId = "shader", kind = "GraphInput", portType = "Vector4", label = "Tint",
                defaultValue = new[] { 1d, .5, .25, 1 }, shaderSettings = new { name = "colorTint", group = "Color" }, tempId = "color" },
            new { op = "node_add", graphId = "shader", kind = "GraphInput", portType = "Texture2D", label = "Texture", tempId = "map" }
        ], project);
        var ids = added.GetProperty("tempIds");
        var property = ids.GetProperty("property").GetGuid();
        var events = ids.GetProperty("events").GetGuid();
        var shader = ids.GetProperty("shader").GetGuid();
        var vfx = ids.GetProperty("vfx").GetGuid();
        Assert.DoesNotContain("OnBeat", await Kinds(property));
        Assert.Contains("OnBeat", await Kinds(events));
        Assert.Contains("VfxEmit", await Kinds(vfx));
        Assert.DoesNotContain("VfxEmit", await Kinds(property));
        Assert.Contains("ShaderPixel", await Kinds(shader, "pixel"));
        Assert.DoesNotContain("ShaderPixel", await Kinds(shader, "vertex"));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "node_add", graphId = property, kind = "VfxEmit" }], project));
        var sample = studio.Document.Graphs.Single(g => g.Id == shader).Graph.Nodes.Single(n => n.Kind == "ShaderSample");
        var extracted = await app.ApplyAsync([
            new { op = "graph_extract", name = "Sample texture", graphId = shader, nodeIds = new[] { sample.Id }, tempId = "child" }
        ], project);
        var child = extracted.GetProperty("tempIds").GetProperty("child").GetGuid();
        Assert.Equal(GraphKind.Shader, studio.Document.Graphs.Single(g => g.Id == child).Kind);
        Assert.DoesNotContain("ShaderPixel", await Kinds(child, "subgraph"));
        var key = ids.GetProperty("color").GetGuid().ToString("N");
        var input = ids.GetProperty("map").GetGuid().ToString("N");
        var logic = await app.InvokeAsync("get_graph", new { graphId = property });
        var output = logic.GetProperty("outputs")[0].GetProperty("output").GetString();
        var edits = await app.ApplyAsync([
            new { op = "track_add", name = "Footage", tempId = "track" },
            new { op = "clip_insert", kind = "shape", trackId = "track", start = new { frame = 0 }, duration = new { seconds = 1 }, tempId = "host" },
            new { op = "component_attach", hostId = "host", graphId = property, tempId = "driver" },
            new { op = "binding_set", objectId = "host", field = "Rotation", controllerId = "driver", output },
            new { op = "component_attach", hostId = "host", graphId = events, tempId = "events" },
            new { op = "component_attach", hostId = "host", graphId = shader, tempId = "visual" },
            new { op = "property_set", objectId = "visual", field = key, value = new[] { .5, 1d, 0, 1 } }
        ]);
        var created = edits.GetProperty("tempIds");
        var host = created.GetProperty("host").GetGuid();
        var visual = created.GetProperty("visual").GetGuid();
        var properties = await app.InvokeAsync("get_properties", new { timelineId, objectId = visual });
        var fields = properties.GetProperty("properties").EnumerateArray().ToArray();
        Assert.Contains(fields, p => p.GetProperty("field").GetString() == "Bindings." + input);
        var value = fields.Single(p => p.GetProperty("field").GetString() == key);
        Assert.Equal([.5, 1, 0, 1], value.GetProperty("manual").EnumerateArray().Select(v => v.GetDouble()));
        var layer = studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == host);
        Assert.Equal(created.GetProperty("driver").GetGuid(), Assert.Single(layer.Drivers["Rotation"]).ControllerId);
        Assert.Equal(new PropertyValue(.5, 1, 0, 1), layer.Effects[2].ExtendedParameters![key]);
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "component_remove", hostId = host, componentId = created.GetProperty("driver").GetGuid() }]));
        await app.ApplyAsync([new { op = "property_set", objectId = visual, field = key, mode = "inherit" }]);
        var restored = await app.InvokeAsync("get_properties", new { timelineId, objectId = visual, field = key });
        Assert.Equal(1, restored.GetProperty("properties")[0].GetProperty("manual")[0].GetDouble());

        async Task<string?[]> Kinds(Guid graphId, string? stage = null)
        {
            var menu = await app.InvokeAsync("list_node_types", stage is null ? new { graphId } : new { graphId, stage });
            return menu.GetProperty("types").EnumerateArray().Select(row => row.GetProperty("kind").GetString()).ToArray();
        }
    }
}
