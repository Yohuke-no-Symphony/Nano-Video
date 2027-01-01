using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Ui.Tests;

internal sealed partial class PublishedMcpProbe
{
    private async Task<JsonElement> Call(string name, object? values = null, string? expectedError = null)
    {
        var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(
            JsonSerializer.Serialize(values ?? new { }, McpJson.Options));
        var reply = await client.CallToolAsync(name, args, cancellationToken: token);
        var data = reply.StructuredContent ?? throw new InvalidDataException(name);
        if (reply.IsError == true)
        {
            Assert.True(expectedError != null && data.GetProperty("code").GetString() == expectedError,
                $"{name} returned {data.GetRawText()}");
        }
        else
        {
            Assert.Null(expectedError);
        }
        return data;
    }

    private static Guid GuidOf(JsonElement element, string name) => element.GetProperty(name).GetGuid();
    private static long Revision(JsonElement value) => value.GetProperty("revision").GetInt64();

    private async Task<JsonElement> Session(string path)
    {
        var result = await Call("list_projects");
        return result.GetProperty("projects").EnumerateArray().Single(item => item.GetProperty("path").GetString() == path);
    }

    private async Task<JsonElement> Job(Guid jobId, string expected = "succeeded")
    {
        while (true)
        {
            var job = await Call("get_job", new { jobId });
            var state = job.GetProperty("state").GetString();
            if (state is "succeeded" or "cancelled" or "failed")
            {
                Assert.True(state == expected, job.GetRawText());
                return job;
            }
            await Task.Delay(40, token);
        }
    }

    private async Task WorkflowAsync(Guid instanceId, ProjectFile a, ProjectFile b)
    {
        signals.Complete("open-project");
        await signals.AwaitAsync("opened");
        var opened = await Session(a.Path);
        var projectId = GuidOf(opened, "projectId");
        var timelineId = GuidOf(opened, "timelineId");
        var assets = await Call("list_assets", new { projectId, missing = true });
        var assetId = GuidOf(Assert.Single(assets.GetProperty("assets").EnumerateArray()), "assetId");
        var queued = await Call("relink_media", new
        {
            projectId, expectedRevision = Revision(opened), requestId = Guid.NewGuid(), assetId,
            path = Path.Combine(root, "replacement.mp4")
        });
        await Job(GuidOf(queued, "jobId"));
        Assert.Empty((await Call("list_assets", new { projectId, missing = true })).GetProperty("assets").EnumerateArray());
        Record($"Cancelled missing media, reopened A in {GuidOf(opened, "windowId")}, session {projectId}, relinked");
        signals.Complete("relinked");
        await signals.AwaitAsync("key-added");
        var editing = await Session(a.Path);
        var expectedRevision = Revision(editing);
        Assert.True(editing.GetProperty("hasUnsavedChanges").GetBoolean());
        var scope = new { kind = "timeline", timelineId };
        var history = await Call("get_history", new { projectId, scope });
        var manual = GuidOf(history.GetProperty("undo"), "editId");
        var clips = await Call("list_clips", new { projectId, timelineId });
        var titles = clips.GetProperty("clips").EnumerateArray()
            .Where(clip => clip.GetProperty("kind").GetString() == "text").ToArray();
        Assert.Equal(2, titles.Length);
        var first = GuidOf(titles[0], "clipId");
        var last = GuidOf(titles[1], "clipId");
        async Task<string> Text(Guid clipId)
        {
            var response = await Call("get_clip", new { projectId, timelineId, clipId });
            return response.GetProperty("text").GetProperty("content").GetString()!;
        }
        Assert.Equal("A", await Text(first));
        Assert.Equal("B", await Text(last));
        var operations = new[]
        {
            new { op = "text_set", clipId = first, text = "Opening" },
            new { op = "text_set", clipId = last, text = "Ending" }
        };
        var preview = await Call("apply_edits", new
        {
            projectId, expectedRevision, requestId = Guid.NewGuid(), scope, dryRun = true, operations
        });
        Assert.False(preview.GetProperty("committed").GetBoolean());
        Assert.Equal(expectedRevision, Revision(preview));
        var second = await Call("project_open", new { instanceId, mode = "new", path = b.Path, requestId = Guid.NewGuid() });
        var secondId = GuidOf(second, "projectId");
        signals.Complete("switch-window");
        await signals.AwaitAsync("switched");
        var request = new { projectId, expectedRevision, requestId = Guid.NewGuid(), scope, operations };
        var edited = await Call("apply_edits", request);
        Assert.True(JsonElement.DeepEquals(edited, await Call("apply_edits", request)));
        Assert.Equal(expectedRevision + 1, Revision(edited));
        await Call("apply_edits", new { projectId, expectedRevision, requestId = Guid.NewGuid(), scope, operations },
            "revision_conflict");
        Assert.Equal("Opening", await Text(first));
        Assert.Equal("Ending", await Text(last));
        var undone = await Call("undo", new
        {
            projectId, scope, expectedRevision = Revision(edited), expectedEditId = GuidOf(edited, "editId"),
            requestId = Guid.NewGuid()
        });
        Assert.Equal(manual, GuidOf(undone.GetProperty("undo"), "editId"));
        signals.Complete("verify-undo");
        await signals.AwaitAsync("undo-ok");
        Record($"Focused B, edited A at revision {expectedRevision}, duplicate receipt and stale rejection verified, undo kept the manual key");
        var redone = await Call("redo", new
        {
            projectId, scope, expectedRevision = Revision(undone),
            expectedEditId = GuidOf(undone.GetProperty("redo"), "editId"), requestId = Guid.NewGuid()
        });
        await Call("project_save", new { projectId, expectedRevision = Revision(redone), requestId = Guid.NewGuid() });
        var saved = ProjectStore.Open(a.Path);
        Assert.Equal("Opening", saved.Document.Sequence.Tracks[0].Clips[0].Text!.Content);
        Assert.Single(saved.Document.Sequence.Tracks[0].Clips[0].Curves.Single().Keys);
        Assert.DoesNotContain(REQUIREMENTS, await File.ReadAllTextAsync(a.Path, token));
        await Close(a.Path, projectId);
        var reopened = await Call("project_open", new { instanceId, mode = "new", path = a.Path, requestId = Guid.NewGuid() });
        var next = GuidOf(reopened, "projectId");
        Assert.NotEqual(next, projectId);
        await Call("project_save", new { projectId, expectedRevision = Revision(redone), requestId = Guid.NewGuid() },
            "project_not_open");
        Record($"Redo, save and reopen preserved both titles and manual key. Old session rejected. New session {next}");
        signals.Complete("verify-reopen");
        await signals.AwaitAsync("quarter");
        await OutputsAsync(next, timelineId, Revision(reopened));
        await Close(a.Path, next);
        var remaining = Assert.Single((await Call("list_projects")).GetProperty("projects").EnumerateArray());
        Assert.Equal(secondId, GuidOf(remaining, "projectId"));
        await Close(b.Path, secondId);
        var final = await Call("list_projects");
        Assert.Empty(final.GetProperty("projects").EnumerateArray());
        Assert.Single(Assert.Single(final.GetProperty("instances").EnumerateArray()).GetProperty("windows").EnumerateArray());
    }

    private async Task Close(string path, Guid projectId)
    {
        var current = await Session(path);
        Assert.False(current.GetProperty("hasUnsavedChanges").GetBoolean());
        await Call("project_close", new { projectId, expectedRevision = Revision(current), requestId = Guid.NewGuid() });
    }
}
