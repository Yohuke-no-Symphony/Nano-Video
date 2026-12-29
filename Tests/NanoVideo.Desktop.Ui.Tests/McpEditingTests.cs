using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpEditingTests
{
    [AvaloniaFact]
    public async Task PreflightCommitRetryHistoryAndSaveUseOneScope()
    {
        var first = new Clip(Guid.NewGuid(), "first", ClipKind.Text, 0, 1) { Text = new("one") };
        var second = first with { Id = Guid.NewGuid(), Name = "second", Start = 1, Text = new("two") };
        var row = new Track(Guid.NewGuid(), "titles", TrackKind.Standard) { Clips = [first, second] };
        var document = ProjectDocument.CreateDefault("Test") with { Sequence = new() { Tracks = [row] } };
        await using var app = new McpStudioFixture(document);
        var studio = app.Studio;
        var scope = app.Scope;
        var target = studio.Document.TimelineId;
        studio.Edit(studio.Document with
        {
            Sequence = TimelineProperties.ChangeTrack(studio.Document.Sequence, row.Id, track => track with { Name = "Manual" })
        });
        var revision = studio.Revision;
        var manual = studio.Edits.Peek(target, true)!.Id;
        object[] ops = [new { op = "text_set", clipId = first.Id, text = "甲" },
            new { op = "text_set", clipId = second.Id, text = "乙" }];
        var preview = await app.ApplyAsync(ops, dryRun: true);
        Assert.True(preview.GetProperty("changed").GetBoolean());
        Assert.False(preview.GetProperty("committed").GetBoolean());
        Assert.Equal(revision, studio.Revision);
        Assert.Equal(manual, studio.Edits.Peek(target, true)!.Id);
        Assert.Equal("two", studio.Document.Sequence.Tracks[0].Clips[1].Text!.Content);
        var request = app.Request("apply_edits", new { operations = ops, scope });
        var response = (await app.Automation.InvokeAsync(request)).Data;
        var editId = response.GetProperty("editId").GetGuid();
        Assert.True(JsonElement.DeepEquals(response, (await app.Automation.InvokeAsync(request)).Data));
        Assert.Equal(revision + 1, studio.Revision);
        Assert.Equal(["甲", "乙"], Texts(studio.Document));
        var history = await app.InvokeAsync("get_history", new { scope });
        Assert.Equal("mcp", history.GetProperty("undo").GetProperty("source").GetString());
        Assert.Equal(editId, history.GetProperty("undo").GetProperty("editId").GetGuid());
        var conflict = await Assert.ThrowsAsync<McpFailure>(() =>
            app.InvokeAsync("undo", new { scope, expectedEditId = manual }));
        Assert.Equal("history_conflict", conflict.Code);
        Assert.False((await app.ApplyAsync(ops)).GetProperty("changed").GetBoolean());
        Assert.Equal(revision + 1, studio.Revision);
        await app.InvokeAsync("undo", new { scope, expectedEditId = editId });
        Assert.Equal(["one", "two"], Texts(studio.Document));
        Assert.Equal("Manual", studio.Document.Sequence.Tracks[0].Name);
        Assert.Equal(manual, studio.Edits.Peek(target, true)!.Id);
        await app.InvokeAsync("redo", new { scope, expectedEditId = editId });
        Assert.Equal(["甲", "乙"], Texts(studio.Document));
        await studio.SaveProjectAsync();
        Assert.Equal(["甲", "乙"], Texts(ProjectStore.Open(studio.File!.Path).Document));

        static IEnumerable<string> Texts(ProjectDocument doc) => doc.Sequence.Tracks[0].Clips.Select(c => c.Text!.Content);
    }

    [AvaloniaFact]
    public async Task FailedLastOperationParentLockAndStaleRevisionLeaveNoPartialEdit()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var original = studio.Document;
        object[] ops =
        [
            new { op = "track_add", name = "Parent", kind = "group", tempId = "parent" },
            new { op = "track_add", name = "Child", parentId = "parent", tempId = "child" },
            new { op = "clip_insert", trackId = "child", kind = "text", text = "Hello", tempId = "title",
                start = new { seconds = 0 }, duration = new { seconds = 2 } },
            new { op = "track_update", trackId = "parent", locked = true },
            new { op = "text_set", clipId = "title", text = "Blocked" }
        ];
        var failure = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync(ops));
        Assert.Equal("track_locked", failure.Code);
        Assert.Equal(4, failure.Details!.Value.GetProperty("operationIndex").GetInt32());
        Assert.Same(original, studio.Document);
        Assert.Null(studio.Edits.Peek(original.TimelineId, true));
        var wrongFlag = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("apply_edits",
            new { scope = app.Scope, operations = ops[..3], dryrun = true }));
        Assert.Equal("invalid_arguments", wrongFlag.Code);
        Assert.Same(original, studio.Document);
        var locked = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. ops[..4],
            new { op = "track_update", trackId = "parent", name = "Renamed", locked = false },
            new { op = "text_set", clipId = "title", text = "Changed" }]));
        Assert.Equal("track_locked", locked.Code);
        Assert.Equal(4, locked.Details!.Value.GetProperty("operationIndex").GetInt32());
        var child = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. ops[..4],
            new { op = "track_update", trackId = "child", volume = 0.8 },
            new { op = "track_add", name = "Unrelated" }]));
        Assert.Equal("track_locked", child.Code);
        Assert.Equal(4, child.Details!.Value.GetProperty("operationIndex").GetInt32());
        Assert.Same(original, studio.Document);
        await app.ApplyAsync([.. ops[..4], new { op = "track_update", trackId = "parent", locked = false },
            new { op = "text_set", clipId = "title", text = "Changed" }], dryRun: true);
        var missing = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. ops[..3],
            new { op = "clip_delete", clipId = Guid.NewGuid() }]));
        Assert.Equal("invalid_reference", missing.Code);
        Assert.Same(original, studio.Document);
        var stale = app.Request("apply_edits", new { scope = app.Scope, operations = ops[..3] });
        studio.Edit(original with { Width = original.Width + 2 });
        var rejected = await Assert.ThrowsAsync<McpFailure>(() => app.Automation.InvokeAsync(stale));
        Assert.Equal("revision_conflict", rejected.Code);
        Assert.Empty(studio.Document.Sequence.Tracks);
        var mixed = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync(ops[..3], new { kind = "project" }));
        Assert.Equal("mixed_history_scope", mixed.Code);
    }

    [AvaloniaFact]
    public async Task TrackSplitTrimTransitionAndMarkerRespectFractionalFrameRate()
    {
        await using var app = new McpStudioFixture();
        var preset = TransitionPresets.All[0];
        var result = await app.ApplyAsync([
            new { op = "timeline_configure", width = 1280, height = 720, frameRate = new { numerator = 30000, denominator = 1001 } },
            new { op = "track_add", tempId = "track", name = "Captions" },
            new { op = "track_add", tempId = "extra", name = "Spare" },
            new { op = "track_move", trackId = "track", index = 1 },
            new { op = "track_remove", trackId = "extra" },
            new { op = "clip_insert", tempId = "clip", kind = "text", trackId = "track", start = new { frame = 30 },
                duration = new { frame = 120 }, text = "Line" },
            new { op = "clip_move", clipId = "clip", start = new { frame = 0 } },
            new { op = "clip_trim", clipId = "clip", duration = new { frame = 90 } },
            new { op = "clip_split", clipId = "clip", time = new { frame = 45 }, tempId = "right" },
            new { op = "transition_set", leftId = "clip", rightId = "right", graphId = preset.Id, duration = new { frame = 3 } },
            new { op = "marker_set", name = "Cut", start = new { frame = 45 }, tempId = "cut" }
        ]);
        var ids = result.GetProperty("tempIds");
        var left = ids.GetProperty("clip").GetGuid();
        var right = ids.GetProperty("right").GetGuid();
        var marker = ids.GetProperty("cut").GetGuid();
        var sequence = app.Studio.Document.Sequence;
        Assert.Equal(1280, app.Studio.Document.Width);
        Assert.Equal(1.5015, Assert.Single(sequence.Markers).Start, 8);
        var row = Assert.Single(sequence.Tracks);
        Assert.Equal(.1001, Assert.Single(row.Transitions).Duration, 8);
        Assert.Equal(right, row.Clips.Single(c => c.Id != left).Id);
        var rejected = await Assert.ThrowsAsync<McpFailure>(() =>
            app.ApplyAsync([new { op = "track_remove", trackId = row.Id }]));
        Assert.Equal("track_not_empty", rejected.Code);
        Assert.Equal(2, rejected.Details!.Value.GetProperty("reason").GetProperty("clipIds").GetArrayLength());
        await app.ApplyAsync([
            new { op = "transition_remove", leftId = left, rightId = right },
            new { op = "marker_remove", markerId = marker },
            new { op = "clip_delete", clipId = right }
        ]);
        row = Assert.Single(app.Studio.Document.Sequence.Tracks);
        Assert.Empty(row.Transitions);
        Assert.Empty(app.Studio.Document.Sequence.Markers);
        Assert.Equal(1.5015, Assert.Single(row.Clips).Duration, 8);
    }

    [Fact]
    public void RemovingAnAdditionalMarkerSourceIsRejected()
    {
        var marker = new TimelineMarker(Guid.NewGuid(), "cue", 0, MarkerKind.Point);
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Bindings = new() { ["markers"] = Guid.NewGuid() }, AdditionalBindings = new() { ["markers"] = [marker.Id] }
        };
        var row = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Effects = [effect] };
        var sequence = new TimelineSequence { Markers = [marker], Tracks = [row] };
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.RemoveMarker(sequence, marker.Id));
    }
}
