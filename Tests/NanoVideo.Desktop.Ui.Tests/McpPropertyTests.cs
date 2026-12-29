using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpPropertyTests
{
    [AvaloniaFact]
    public async Task FractionalRateKeepsBothAxesAndRejectsAnyImplicitReplacement()
    {
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 1.001, 4) { Text = new("Name"), SourceIn = .25, Speed = 2 };
        await using var app = new McpStudioFixture(Title(clip));
        var timelineId = app.Studio.Document.TimelineId;
        var objectId = clip.Id;
        const string FIELD = "Position";
        var batch = await app.ApplyAsync([
            new { op = "key_set", objectId, field = FIELD, time = new { frame = 30 }, value = new[] { 1, 3 },
                interpolation = "step", interpolationY = "cubic", outTangentY = 4 },
            new { op = "key_set", objectId, field = FIELD, time = new { localSeconds = 2.002 }, value = new { x = 7, y = 12 },
                inTangentY = -2 }
        ]);
        Assert.True(batch.GetProperty("committed").GetBoolean());
        AnimationCurve Curve() => Assert.Single(app.Studio.Document.Sequence.Tracks[0].Clips[0].Curves);
        var original = Curve();
        var originalY = Enumerable.Range(0, 25).Select(i => original.EvaluateVector(i / 12d).Y).ToArray();
        var keys = await app.InvokeAsync("list_keyframes", new { timelineId, objectId, field = FIELD, timeDomain = "frame" });
        var first = keys.GetProperty("keyframes")[0];
        Assert.Equal("step", first.GetProperty("interpolation").GetString());
        Assert.Equal("cubic", first.GetProperty("interpolationY").GetString());
        Assert.Equal(30, first.GetProperty("time").GetDouble(), 7);
        Assert.Equal(.25, first.GetProperty("position").GetProperty("sourceSeconds").GetDouble(), 7);
        await app.ApplyAsync([new { op = "key_set", objectId, field = FIELD, time = new { frame = 60 },
            component = "x", value = 10, interpolation = "smooth" }]);
        Assert.Equal(3, Curve().Keys.Length);
        Assert.Equal(10, Curve().Keys[1].Vector.X);
        for (var i = 0; i < originalY.Length; i++)
        {
            Assert.Equal(originalY[i], Curve().EvaluateVector(i / 12d).Y, 7);
        }
        var revision = app.Studio.Revision;
        foreach (var operation in new object[]
        {
            new { op = "key_set", objectId, field = FIELD, time = new { frame = 60 }, value = new[] { 0, 2 } },
            new { op = "key_move", objectId, field = FIELD, time = new { frame = 30 }, oldTime = new { frame = 60 } }
        })
        {
            var error = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([operation]));
            Assert.Equal("key_conflict", error.Code);
            Assert.Equal(revision, app.Studio.Revision);
        }
        await app.ApplyAsync([
            new { op = "key_set", objectId, field = FIELD, oldTime = new { frame = 60 }, time = new { frame = 60 }, component = "x", value = 15 },
            new { op = "key_move", objectId, field = FIELD, time = new { sourceSeconds = 1.25 }, oldTime = new { frame = 60 } },
            new { op = "key_remove", objectId, field = FIELD, time = new { frame = 90 } }
        ]);
        var moved = Curve().Keys[1];
        Assert.Equal(.5, moved.Time, 8);
        Assert.Equal(15, moved.Vector.X);
        Assert.Equal(originalY[0], Curve().Keys[0].Vector.Y);
        var property = await app.InvokeAsync("get_properties", new { timelineId, objectId, field = FIELD, time = new { localSeconds = .5 } });
        Assert.Equal(15, property.GetProperty("properties")[0].GetProperty("sample").GetProperty("value")[0].GetDouble());
    }

    [AvaloniaFact]
    public async Task TwoLevelOverridesAndDriversOnlyChangeOneEnclosingClip()
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 6) { Text = new("Shared") };
        var source = TimelineFiles.Prepare(new ProjectFile("Test.nvproj", Title(title))).Document;
        var inner = new Clip(Guid.NewGuid(), "Inside", ClipKind.Composition, 0, 3)
        {
            CompositionId = source.TimelineId, Speed = 2
        };
        var middle = TimelineFiles.Create(source, "Middle") with { Sequence = Sequence(inner) };
        var left = new Clip(Guid.NewGuid(), "First", ClipKind.Composition, 1, 3) { CompositionId = middle.TimelineId };
        var right = left with { Id = Guid.NewGuid(), Name = "Second", Start = 4 };
        var parent = TimelineFiles.Create(middle, "Parent") with { Sequence = Sequence(left, right) };
        await using var app = new McpStudioFixture(parent);
        var timelineId = parent.TimelineId;
        var objectId = title.Id;
        var instancePath = new[] { left.Id, inner.Id };
        var edit = await app.ApplyAsync([
            new { op = "property_set", objectId, field = "Content", instancePath, text = "Instance" },
            new { op = "property_set", objectId, field = "Opacity", instancePath, value = .8 },
            new { op = "key_set", objectId, field = "Position", instancePath, time = new { seconds = 2 }, value = new[] { 1, 2 } },
            new { op = "binding_set", objectId, field = "Opacity", instancePath, value = .5, operation = "multiply", tempId = "drive" }
        ]);
        var driver = edit.GetProperty("tempIds").GetProperty("drive").GetGuid();
        async Task<JsonElement> Read(Guid root, string field)
        {
            var fields = await app.InvokeAsync("get_properties", new { timelineId, objectId, field, instancePath = new[] { root, inner.Id } });
            return fields.GetProperty("properties")[0];
        }
        Assert.Equal("Instance", (await Read(left.Id, "Content")).GetProperty("manual").GetString());
        Assert.Equal("Shared", (await Read(right.Id, "Content")).GetProperty("manual").GetString());
        Assert.Equal(.4, (await Read(left.Id, "Opacity")).GetProperty("sample").GetProperty("value").GetDouble(), 8);
        Assert.Equal(1, (await Read(right.Id, "Opacity")).GetProperty("sample").GetProperty("value").GetDouble());
        var keys = await app.InvokeAsync("list_keyframes", new { timelineId, objectId, field = "Position", instancePath });
        Assert.Equal(2, keys.GetProperty("keyframes")[0].GetProperty("position").GetProperty("localSeconds").GetDouble(), 6);
        await app.ApplyAsync([
            new { op = "binding_remove", objectId, field = "Opacity", instancePath, bindingId = driver },
            new { op = "property_set", objectId, field = "Content", instancePath, mode = "inherit" }
        ]);
        Assert.Equal("Shared", (await Read(left.Id, "Content")).GetProperty("manual").GetString());
        Assert.Equal(.8, (await Read(left.Id, "Opacity")).GetProperty("sample").GetProperty("value").GetDouble());
        await app.Studio.SaveProjectAsync();
        var reopened = ProjectStore.Open(app.Studio.File!.Path).Document;
        var instances = reopened.Sequence.Tracks[0].Clips;
        Assert.Empty(instances[1].PropertyOverrides);
        var intermediate = CompositionGraph.Resolve(reopened, instances[0]);
        var resolved = CompositionGraph.Resolve(intermediate, intermediate.Sequence.Tracks[0].Clips[0]);
        Assert.Equal(.8, resolved.Sequence.Tracks[0].Clips[0].Transform.Opacity, 7);
    }

    [AvaloniaFact]
    public async Task AttachReorderInheritAndDetachRetainThePublishedDefaultAndRejectMissingScripts()
    {
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Name") };
        var graph = EffectGraphs.Create(GraphKind.Filter, "Filter");
        var input = Subgraphs.Port(true, "Amount", "Number", 0, 0, .86);
        graph = graph with { Graph = graph.Graph with { Nodes = [.. graph.Graph.Nodes, input] } };
        await using var app = new McpStudioFixture(Title(clip) with { Graphs = [graph] });
        var timelineId = app.Studio.Document.TimelineId;
        var hostId = clip.Id;
        var field = input.Id.ToString("N");
        var attached = await app.ApplyAsync([
            new { op = "effect_attach", hostId, graphId = graph.Id, tempId = "a" },
            new { op = "effect_attach", hostId, graphId = graph.Id, tempId = "b" },
            new { op = "property_set", objectId = "a", field, value = .4 },
            new { op = "effect_reorder", hostId, effectId = "b", destinationId = "a" }
        ]);
        var a = attached.GetProperty("tempIds").GetProperty("a").GetGuid();
        var b = attached.GetProperty("tempIds").GetProperty("b").GetGuid();
        EffectInstance[] Effects() => app.Studio.Document.Sequence.Tracks[0].Clips[0].Effects;
        Assert.Equal([b, a], Effects().Select(e => e.Id));
        async Task<double> Amount(Guid objectId)
        {
            var fields = await app.InvokeAsync("get_properties", new { timelineId, objectId, field });
            return fields.GetProperty("properties")[0].GetProperty("sample").GetProperty("value").GetDouble();
        }
        Assert.Equal(.4, await Amount(a), 7);
        Assert.Equal(.86, await Amount(b), 7);
        var restored = await app.ApplyAsync([
            new { op = "property_set", objectId = a, field, mode = "inherit" },
            new { op = "effect_remove", hostId, effectId = b }
        ]);
        Assert.Equal(.86, await Amount(a), 7);
        Assert.Single(Effects());
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = restored.GetProperty("editId").GetGuid() });
        Assert.Equal(.4, await Amount(a), 7);
        var before = app.Studio.Document;
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "effect_remove", hostId, effectId = a },
            new { op = "component_attach", hostId, scriptId = Guid.NewGuid() }
        ]));
        Assert.Same(before, app.Studio.Document);
    }

    private static ProjectDocument Title(Clip clip) => new("Title", 320, 180, new(30000, 1001)) { Sequence = Sequence(clip) };

    private static TimelineSequence Sequence(params Clip[] clips) =>
        new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = clips }] };
}
