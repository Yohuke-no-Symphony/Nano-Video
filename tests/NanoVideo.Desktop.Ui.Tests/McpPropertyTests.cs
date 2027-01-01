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
    public async Task Vector3AndLayoutSizeRoundTripWithoutDroppingAxesOrChangingSharedTime()
    {
        var input = GraphModes.Input("Direction", "Vector3", 0, 0);
        var output = GraphModes.Output("Result", "Vector3", 300, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Direction", new([input, output],
            [new(input.Id, "value", output.Id, "value")])) { Kind = GraphKind.Property };
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id) { Role = EffectRole.PropertyGraph };
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 3) { Shape = new(), Effects = [effect] };
        await using var app = new McpStudioFixture(Title(clip) with { Graphs = [graph] });
        var field = input.Id.ToString("N");
        var objectId = effect.Id;
        var timelineId = app.Studio.Document.TimelineId;
        var time = new { localSeconds = 0 };
        var end = new { localSeconds = 2 };
        await app.ApplyAsync([
            new { op = "property_set", objectId = clip.Id, field = "LayoutSize", value = new { x = 320, y = 160 } },
            new { op = "key_set", objectId = clip.Id, field = "LayoutSize", time, value = new[] { 80, 40 } },
            new { op = "key_set", objectId = clip.Id, field = "LayoutSize", time = end, value = new[] { 160, 80 } },
            new { op = "key_set", objectId, field, time, value = new { x = 1, y = 3, z = -1 },
                interpolation = "cubic", outTangent = -2, interpolationY = "smooth", interpolationZ = "cubic", outTangentZ = 4 },
            new { op = "key_set", objectId, field, time = end, value = new[] { 3, 5, 1 }, inTangentZ = 2 }
        ]);
        static AnimationCurve Curve(ProjectDocument project) => Assert.Single(project.Sequence.Tracks[0].Clips[0].Effects[0].Curves);
        var before = Curve(app.Studio.Document);
        var keys = await app.InvokeAsync("list_keyframes", new { timelineId, objectId, field });
        Assert.Equal(4, keys.GetProperty("keyframes")[0].GetProperty("outTangentZ").GetDouble());
        Assert.Equal("cubic", keys.GetProperty("keyframes")[0].GetProperty("interpolationZ").GetString());
        var middle = new { localSeconds = 1 };
        await app.ApplyAsync([new { op = "key_set", objectId, field, time = middle, component = "z",
            value = 42, interpolation = "step" }]);
        var observed = await app.InvokeAsync("get_properties", new { timelineId, objectId, field, time = middle });
        var direction = observed.GetProperty("properties")[0];
        Assert.Equal("vector", direction.GetProperty("semantic").GetString());
        Assert.Equal("z", direction.GetProperty("axes")[2].GetString());
        Assert.Equal(42, direction.GetProperty("sample").GetProperty("value")[2].GetDouble());
        var metadata = await app.InvokeAsync("get_properties", new { timelineId, objectId = clip.Id, field = "LayoutSize" });
        var layout = metadata.GetProperty("properties")[0];
        Assert.Equal("size", layout.GetProperty("semantic").GetString());
        Assert.Equal("width", layout.GetProperty("axes")[0].GetString());
        Assert.Equal("height", layout.GetProperty("axes")[1].GetString());
        var revision = app.Studio.Revision;
        foreach (var invalid in new object[]
        {
            new { op = "key_set", objectId, field, time = middle, oldTime = middle, value = new[] { 1, 2 } },
            new { op = "key_set", objectId = clip.Id, field = "LayoutSize", time = middle, component = "z", value = 10 },
            new { op = "key_set", objectId = clip.Id, field = "LayoutSize", time = middle, value = new[] { 0, 1 } }
        })
        {
            await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([invalid]));
            Assert.Equal(revision, app.Studio.Revision);
        }
        await app.ApplyAsync([new { op = "key_set", objectId = clip.Id, field = "LayoutSize", time = middle,
            component = "width", value = 112 }]);
        await app.Studio.SaveProjectAsync();
        var reopened = ProjectStore.Open(app.Studio.File!.Path).Document;
        var layer = reopened.Sequence.Tracks[0].Clips[0];
        Assert.Equal(320, layer.Box!.Width);
        Assert.Equal(new Vector2(112, 60), Assert.Single(layer.Curves).EvaluateVector(1));
        var after = Curve(reopened);
        Assert.Equal(3, after.Keys.Length);
        Assert.Equal(42, after.EvaluateVector3(1.5).Z);
        for (var i = 0; i <= 24; i++)
        {
            var expected = before.EvaluateVector3(i / 12d);
            var actual = after.EvaluateVector3(i / 12d);
            Assert.Equal(expected.X, actual.X, 8);
            Assert.Equal(expected.Y, actual.Y, 8);
        }
    }

    [AvaloniaFact]
    public async Task FourChannelGraphValuesPersistOnOnlyTheSelectedCompositionInstance()
    {
        var sourcePort = GraphModes.Input("Channels", "Vector4", 0, 0);
        var outputPort = GraphModes.Output("Result", "Vector4", 300, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Channels", new([sourcePort, outputPort],
            [new(sourcePort.Id, "value", outputPort.Id, "value")])) { Kind = GraphKind.Property };
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id) { Role = EffectRole.PropertyGraph };
        var title = new Clip(Guid.NewGuid(), "Subject", ClipKind.Shape, 0, 3) { Shape = new(), Effects = [effect] };
        var source = TimelineFiles.Prepare(new ProjectFile("Source.nvproj", Title(title) with { Graphs = [graph] })).Document;
        var left = new Clip(Guid.NewGuid(), "Left", ClipKind.Composition, 0, 3) { CompositionId = source.TimelineId };
        var right = left with { Id = Guid.NewGuid(), Name = "Right", Start = 3 };
        var parent = TimelineFiles.Create(source, "Parent") with { Sequence = Sequence(left, right) };
        await using var app = new McpStudioFixture(parent);
        var instancePath = new[] { left.Id };
        var field = sourcePort.Id.ToString("N");
        var objectId = effect.Id;
        var channels = new[] { 4, 3, 2, 1 };
        await app.ApplyAsync([new { op = "property_set", objectId, field, instancePath, value = channels }]);
        var property = await app.InvokeAsync("get_properties", new { timelineId = parent.TimelineId, objectId, field, instancePath });
        Assert.Equal(channels, property.GetProperty("properties")[0].GetProperty("manual").EnumerateArray().Select(item => item.GetInt32()));
        await app.Studio.SaveProjectAsync();
        var reopened = ProjectStore.Open(app.Studio.File!.Path).Document;
        EffectInstance Instance(int index) => CompositionGraph.Resolve(reopened, reopened.Sequence.Tracks[0].Clips[index])
            .Sequence.Tracks[0].Clips[0].Effects.Single();
        var value = Instance(0).ExtendedParameters![field];
        Assert.Equal(channels.Select(channel => (double)channel), Enumerable.Range(0, value.Count).Select(i => value[i]));
        Assert.Null(Instance(1).ExtendedParameters);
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

    [AvaloniaFact]
    public async Task SuspendedOverridesCanBeInspectedReboundRestoredAndDiscardedWithoutOverwritingAnotherEdit()
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Source") };
        var source = TimelineFiles.Prepare(new ProjectFile("Source.nvproj", Title(title))).Document;
        var replacement = title with { Id = Guid.NewGuid(), Text = new("Alternate") };
        var alternate = TimelineFiles.Create(source, "Alternative") with { Sequence = Sequence(replacement) };
        var clipId = Guid.NewGuid();
        var child = new Clip(clipId, "Instance", ClipKind.Composition, 0, 3) { CompositionId = source.TimelineId };
        var parent = TimelineFiles.Create(alternate, "Parent") with { Sequence = Sequence(child) };
        await using var app = new McpStudioFixture(parent);
        var timelineId = parent.TimelineId;
        var instancePath = new[] { clipId };
        Clip Current() => app.Studio.Document.Sequence.Tracks.Single().Clips.Single();
        async Task<JsonElement> Suspended()
        {
            var inspected = await app.InvokeAsync("get_clip", new { timelineId, clipId, includeOverrideTargets = true });
            return inspected.GetProperty("suspendedOverrides");
        }
        await app.ApplyAsync([
            new { op = "property_set", instancePath, objectId = title.Id, field = "Content", text = "Only here" },
            new { op = "property_set", instancePath, objectId = title.Id, field = "Opacity", value = .4 },
            new { op = "content_replace", clipId, kind = "composition", compositionId = alternate.TimelineId }
        ]);
        var saved = (await Suspended()).EnumerateArray().ToArray();
        Assert.Equal(2, saved.Length);
        var text = saved.Single(item => item.GetProperty("field").GetString() == "Content");
        var textId = text.GetProperty("overrideId").GetGuid();
        var opacityId = saved.Single(item => item.GetProperty("field").GetString() == "Opacity")
            .GetProperty("overrideId").GetGuid();
        Assert.Equal(source.TimelineId, text.GetProperty("compositionId").GetGuid());
        var references = await app.InvokeAsync("list_references", new { timelineId = source.TimelineId });
        Assert.Contains(references.GetProperty("references").EnumerateArray(), item =>
            item.GetProperty("suspended").GetBoolean() && item.GetProperty("overrideId").GetGuid() == textId);
        Assert.False(text.GetProperty("canRestore").GetBoolean());
        var choice = text.GetProperty("compatibleTargets").EnumerateArray().Single();
        Assert.Equal(clipId, choice.GetProperty("instancePath")[0].GetGuid());
        Assert.Equal(replacement.Id, choice.GetProperty("objectId").GetGuid());
        var before = app.Studio.Document;
        var rebind = new { op = "override_restore", clipId, overrideId = textId, instancePath,
            objectId = replacement.Id, field = "Content" };
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "override_restore", clipId, overrideId = textId }
        ]));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "override_restore", clipId, overrideId = textId, instancePath, objectId = replacement.Id, field = "Opacity" }
        ]));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "property_set", instancePath, objectId = replacement.Id, field = "Content", text = "In use" }, rebind
        ]));
        Assert.Same(before, app.Studio.Document);
        var rebound = await app.ApplyAsync([rebind, new { op = "override_discard", clipId, overrideId = opacityId }]);
        Assert.Empty((await Suspended()).EnumerateArray());
        Assert.Equal("Only here", CompositionGraph.Resolve(app.Studio.Document, Current()).Sequence.Tracks[0].Clips[0].Text?.Content);
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = rebound.GetProperty("editId").GetGuid() });
        Assert.Equal(2, (await Suspended()).GetArrayLength());
        await app.ApplyAsync([new { op = "content_replace", clipId, kind = "composition", compositionId = source.TimelineId }]);
        Assert.All((await Suspended()).EnumerateArray(), item => Assert.True(item.GetProperty("canRestore").GetBoolean()));
        await app.ApplyAsync([
            new { op = "override_restore", clipId, overrideId = textId },
            new { op = "override_restore", clipId, overrideId = opacityId }
        ]);
        var resolved = CompositionGraph.Resolve(app.Studio.Document, Current()).Sequence.Tracks[0].Clips[0];
        Assert.Equal("Only here", resolved.Text?.Content);
        Assert.Equal(.4, resolved.Transform.Opacity, 6);
        Assert.Null(Current().SuspendedOverrides);
    }

    [AvaloniaFact]
    public async Task CompatibleGeneratorsKeepTheirIdsAndIncompatibleEditsCanBeRestoredOrDiscarded()
    {
        var input = Subgraphs.Port(true, "Amount", "Number", 0, 0, .1);
        var graph = EffectGraphs.Create(GraphKind.Generator, "Generator");
        graph = graph with { Graph = graph.Graph with { Nodes = [.. graph.Graph.Nodes, input] } };
        var alternate = graph with { Id = Guid.NewGuid(), Name = "Generator 2" };
        var generator = new EffectInstance(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "Drawing", ClipKind.Effect, 0, 3) { Generator = generator };
        var incompatible = EffectGraphs.Create(GraphKind.Generator, "Other");
        await using var app = new McpStudioFixture(Title(clip) with { Graphs = [graph, alternate, incompatible] });
        var field = input.Id.ToString("N");
        await app.ApplyAsync([
            new { op = "property_set", objectId = generator.Id, field, value = .7 },
            new { op = "content_replace", clipId = clip.Id, kind = "generator", graphId = alternate.Id }
        ]);
        var effect = app.Studio.Document.Sequence.Tracks[0].Clips[0].Generator!;
        Assert.Equal(generator.Id, effect.Id);
        Assert.Equal(alternate.Id, effect.GraphId);
        var properties = await app.InvokeAsync("get_properties", new
        {
            timelineId = app.Studio.Document.TimelineId, objectId = generator.Id, field
        });
        Assert.Equal(.7, properties.GetProperty("properties")[0].GetProperty("manual").GetDouble(), 7);
        var timelineId = app.Studio.Document.TimelineId;
        var clipId = clip.Id;
        var generatorId = generator.Id;
        await app.ApplyAsync([new { op = "content_replace", clipId, kind = "generator", graphId = incompatible.Id }]);
        var inspected = await app.InvokeAsync("get_clip", new { timelineId, clipId });
        Assert.NotEqual(generatorId, inspected.GetProperty("generator").GetProperty("id").GetGuid());
        Assert.Equal(generatorId, inspected.GetProperty("suspendedGenerators")[0].GetProperty("id").GetGuid());
        var refs = await app.InvokeAsync("list_references", new { graphId = alternate.Id });
        var saved = Assert.Single(refs.GetProperty("references").EnumerateArray());
        Assert.True(saved.GetProperty("suspended").GetBoolean());
        Assert.Equal(generatorId, saved.GetProperty("objectId").GetGuid());
        await app.ApplyAsync([new { op = "content_replace", clipId, kind = "generator", generatorId }]);
        var restored = app.Studio.Document.Sequence.Tracks[0].Clips[0].Generator!;
        Assert.Equal(generatorId, restored.Id);
        Assert.Equal(alternate.Id, restored.GraphId);
        Assert.Equal(.7, restored.Parameters[field], 7);
        await app.ApplyAsync([
            new { op = "content_replace", clipId, kind = "empty" },
            new { op = "generator_discard", clipId, generatorId }
        ]);
        var empty = app.Studio.Document.Sequence.Tracks[0].Clips[0];
        Assert.Null(empty.SuspendedGenerators);
        Assert.Null(empty.Generator);
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "content_replace", clipId, kind = "generator", generatorId }
        ]));
    }

    private static ProjectDocument Title(Clip clip) => new("Title", 320, 180, new(30000, 1001)) { Sequence = Sequence(clip) };

    private static TimelineSequence Sequence(params Clip[] clips) =>
        new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = clips }] };
}
