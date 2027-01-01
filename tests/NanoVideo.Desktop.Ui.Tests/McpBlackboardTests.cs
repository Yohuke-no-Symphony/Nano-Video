using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpBlackboardTests
{
    [AvaloniaFact]
    public async Task OneVariableControlsTwoFieldsAndUnbindingRestoresBothOriginals()
    {
        var first = new Clip(Guid.NewGuid(), "First", ClipKind.Text, 0, 1) { Text = new("Alpha") };
        var second = first with { Id = Guid.NewGuid(), Start = 1, Text = new("Beta") };
        var child = Source(first, second);
        var parent = TimelineFiles.Create(child, "Parent");
        await using var app = new McpStudioFixture(parent);
        var scope = new { kind = "timeline", timelineId = child.TimelineId };
        var edits = new object[]
        {
            new { op = "variable_add", tempId = "title", name = "Title", objectId = first.Id, field = "Content" },
            new { op = "variable_bind", variableId = "title", objectId = second.Id, field = "Content" },
            new { op = "variable_update", variableId = "title", name = "Caption", text = "Changed" },
            new { op = "marker_set", name = "Cut", start = new { seconds = 1 }, tempId = "cut", alignment = true }
        };
        var dry = await app.ApplyAsync(edits, scope, dryRun: true);
        Assert.False(dry.GetProperty("committed").GetBoolean());
        Assert.Empty(app.Studio.Document.Timelines.Single(t => t.Id == child.TimelineId).Sequence.Blackboard.Variables);
        var result = await app.ApplyAsync(edits, scope);
        var variableId = result.GetProperty("tempIds").GetProperty("title").GetGuid();
        var markerId = result.GetProperty("tempIds").GetProperty("cut").GetGuid();
        var data = await app.InvokeAsync("get_timeline_blackboard", new { scope.timelineId });
        Assert.Equal(parent.TimelineId, app.Studio.Document.TimelineId);
        Assert.Equal(markerId, data.GetProperty("alignmentMarkerId").GetGuid());
        Assert.Equal(2, data.GetProperty("bindings").GetArrayLength());
        var variable = data.GetProperty("variables")[0];
        Assert.Equal("Caption", variable.GetProperty("name").GetString());
        Assert.Equal(variableId, variable.GetProperty("variableId").GetGuid());
        Assert.Equal("Changed", variable.GetProperty("defaultValue").GetString());
        var fields = await app.InvokeAsync("get_properties", new { scope.timelineId, objectId = second.Id, field = "Content" });
        var property = fields.GetProperty("properties")[0];
        Assert.False(property.GetProperty("writable").GetBoolean());
        Assert.Equal(variableId, property.GetProperty("boundVariableId").GetGuid());
        Assert.Equal("Changed", property.GetProperty("sample").GetProperty("value").GetString());
        var revision = app.Studio.Revision;
        foreach (var invalid in new object[]
        {
            new { op = "text_set", clipId = first.Id, text = "Bypass" },
            new { op = "property_set", objectId = second.Id, field = "Content", text = "Bypass" },
            new { op = "variable_bind", variableId, objectId = second.Id, field = "Opacity" },
            new { op = "variable_remove", variableId },
            new { op = "marker_set", markerId, alignment = true, kind = "chapter" }
        })
        {
            await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync(
                [new { op = "variable_update", variableId, name = "Roll back" }, invalid], scope));
            Assert.Equal(revision, app.Studio.Revision);
        }
        await app.ApplyAsync([
            new { op = "variable_unbind", variableId, objectId = first.Id, field = "Content" },
            new { op = "variable_unbind", objectId = second.Id, field = "Content" },
            new { op = "variable_remove", variableId },
            new { op = "marker_set", markerId, alignment = false }
        ], scope);
        var restored = app.Studio.Document.Timelines.Single(t => t.Id == child.TimelineId).Sequence;
        Assert.Null(restored.AlignmentMarkerId);
        Assert.Empty(restored.Blackboard.Variables);
        Assert.Empty(restored.Blackboard.Bindings);
        Assert.Equal(["Alpha", "Beta"], restored.Tracks[0].Clips.Select(c => c.Text!.Content));
    }

    [AvaloniaFact]
    public async Task PublicInputSupportsManualKeysDriversInheritanceAndInstanceIsolation()
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Title") };
        var child = Source(title);
        var amount = new TimelineVariable(Guid.NewGuid(), "Fade", BlackboardKind.Number, new() { Value = .4 });
        var hidden = amount with { Id = Guid.NewGuid(), Name = "Hidden", IsPublic = false };
        child = child with { Sequence = child.Sequence with
        {
            Blackboard = new() { Variables = [amount, hidden], Bindings = [new(amount.Id, new(new(title.Id, "Opacity")))] }
        } };
        var left = new Clip(Guid.NewGuid(), "Intro", ClipKind.Composition, 1, 3) { CompositionId = child.TimelineId };
        var right = left with { Id = Guid.NewGuid(), Name = "Outro", Start = 4 };
        var parent = TimelineFiles.Create(child, "Parent") with { Sequence = Sequence(left, right) };
        await using var app = new McpStudioFixture(parent);
        var timelineId = parent.TimelineId;
        var objectId = left.Id;
        var field = TimelineBlackboard.Key(amount.Id);
        var time = new { localSeconds = 1 };
        await app.ApplyAsync([
            new { op = "property_set", objectId, field, value = .7 },
            new { op = "key_set", objectId, field, time, value = .6 },
            new { op = "binding_set", objectId, field, operation = "multiply", value = .5, tempId = "gain" }
        ]);
        var local = await app.InvokeAsync("get_properties", new { timelineId, objectId, field, time });
        var input = local.GetProperty("properties")[0];
        Assert.Equal(amount.Id, input.GetProperty("variableId").GetGuid());
        Assert.Equal(.7, input.GetProperty("manual").GetDouble());
        Assert.Equal(.3, input.GetProperty("sample").GetProperty("value").GetDouble(), 6);
        Assert.True(input.GetProperty("isOverride").GetBoolean());
        var inherited = await app.InvokeAsync("get_properties", new { timelineId, objectId = right.Id, field });
        var other = inherited.GetProperty("properties")[0];
        Assert.True(other.GetProperty("isInherited").GetBoolean());
        Assert.Equal(.4, other.GetProperty("manual").GetDouble());
        var revision = app.Studio.Revision;
        foreach (var invalid in new object[]
        {
            new { op = "property_set", objectId, field = TimelineBlackboard.Key(hidden.Id), value = .8 },
            new { op = "property_set", objectId, field, value = new[] { .5, .3 } },
            new { op = "key_set", objectId = title.Id, field = "Opacity", time, value = .1, instancePath = new[] { left.Id } },
            new { op = "binding_set", objectId = title.Id, field = "Opacity", value = .1, instancePath = new[] { left.Id } }
        })
        {
            await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([invalid]));
            Assert.Equal(revision, app.Studio.Revision);
        }
        await app.ApplyAsync([new { op = "property_set", objectId, field, mode = "inherit" }]);
        var current = app.Studio.Document.Sequence.Tracks[0].Clips[0];
        Assert.Empty(current.BlackboardInputs);
        Assert.Single(current.Curves);
        Assert.Single(current.Drivers);
        Assert.Empty(app.Studio.Document.Sequence.Tracks[0].Clips[1].Drivers);
        await app.ApplyAsync([
            new { op = "key_set", objectId, field = "Opacity", time, value = .8 },
            new { op = "variable_add", objectId, field, name = "Parent fade", value = .9 }
        ]);
        var direct = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync(
            [new { op = "property_set", objectId, field, value = .1 }]));
        Assert.Equal("read_only", direct.Code);
        var reset = await app.ApplyAsync([new { op = "variable_reset", clipId = objectId }]);
        var sequence = app.Studio.Document.Sequence;
        Assert.Empty(sequence.Blackboard.Bindings);
        Assert.Single(sequence.Blackboard.Variables);
        Assert.Empty(sequence.Tracks[0].Clips[0].Drivers);
        Assert.Equal("Opacity", Assert.Single(sequence.Tracks[0].Clips[0].Curves).Property);
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = reset.GetProperty("editId").GetGuid() });
        Assert.Single(app.Studio.Document.Sequence.Blackboard.Bindings);
        Assert.Equal(2, app.Studio.Document.Sequence.Tracks[0].Clips[0].Curves.Length);
        await app.ApplyAsync([new { op = "content_replace", clipId = objectId, kind = "empty" }]);
        var switched = await app.InvokeAsync("get_clip", new { timelineId, clipId = objectId, includeOverrideTargets = true });
        var saved = Assert.Single(switched.GetProperty("suspendedOverrides").EnumerateArray());
        Assert.True(saved.GetProperty("isInput").GetBoolean());
        Assert.Equal(amount.Id, saved.GetProperty("variableId").GetGuid());
        Assert.Equal(objectId, saved.GetProperty("objectId").GetGuid());
        Assert.Empty(saved.GetProperty("compatibleTargets").EnumerateArray());
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "override_restore", clipId = objectId, overrideId = saved.GetProperty("overrideId").GetGuid() }
        ]));
        await app.ApplyAsync([
            new { op = "content_replace", clipId = objectId, kind = "composition", compositionId = child.TimelineId }
        ]);
        Assert.Single(app.Studio.Document.Sequence.Blackboard.Bindings);
        Assert.Equal(2, app.Studio.Document.Sequence.Tracks[0].Clips[0].Curves.Length);
    }

    [AvaloniaFact]
    public async Task ExplicitDefinitionsCheckKindsChoicesAndHistoryScope()
    {
        var item = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, 1) { Shape = new() };
        await using var app = new McpStudioFixture(Source(item));
        await app.ApplyAsync([
            new { op = "variable_add", name = "Mode", kind = "enum", choices = new[] { "A", "B" }, value = "B" },
            new { op = "variable_add", name = "Visible", kind = "boolean", value = false, isPublic = false },
            new { op = "variable_add", name = "Tint", kind = "color", value = 2147483648U, tempId = "tint" },
            new { op = "variable_bind", variableId = "tint", objectId = item.Id, field = "Fill" }
        ]);
        var board = app.Studio.Document.Sequence.Blackboard;
        Assert.Equal(1, board.Variables[0].DefaultValue.Value!.Value.X);
        Assert.False(board.Variables[1].IsPublic);
        Assert.Equal(0x80000000U, BlackboardResolver.Apply(app.Studio.Document).Sequence.Tracks[0].Clips[0].Shape!.Fill);
        var invalid = new { op = "variable_add", name = "Bad", kind = "vector2", value = 4 };
        var failure = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([invalid], new { kind = "project" }));
        Assert.Equal("mixed_history_scope", failure.Code);
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([invalid]));
        Assert.Equal(3, app.Studio.Document.Sequence.Blackboard.Variables.Length);
    }

    [AvaloniaFact]
    public async Task CompositionInsertionUsesChildRangeTrimRateAndExplicitPictureOnlyStream()
    {
        var child = Source(new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 10) { Text = new("Title") }) with
        {
            Range = new(2, 8)
        };
        var parent = TimelineFiles.Create(child, "Parent");
        await using var app = new McpStudioFixture(parent);
        await app.ApplyAsync([
            new { op = "track_add", name = "Overlay", tempId = "overlay" },
            new { op = "clip_insert", trackId = "overlay", kind = "composition", compositionId = child.TimelineId,
                sourceInSeconds = 1, speed = 2, start = new { seconds = 3 }, streams = "videoOnly" }
        ]);
        var clip = Assert.Single(app.Studio.Document.Sequence.Tracks[0].Clips);
        Assert.Equal(2.5, clip.Duration.TotalSeconds);
        Assert.Equal(1, clip.SourceIn);
        Assert.Equal(6, clip.SourceDuration);
        Assert.Equal(2, clip.Speed);
        Assert.False(clip.IncludeAudio);
    }

    private static ProjectDocument Source(params Clip[] clips) => TimelineFiles.Prepare(
        new("Show.nvproj", new("Show", 160, 90, new(30)) { Sequence = Sequence(clips) })).Document;

    private static TimelineSequence Sequence(params Clip[] clips) => new()
    {
        Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = clips }]
    };
}
