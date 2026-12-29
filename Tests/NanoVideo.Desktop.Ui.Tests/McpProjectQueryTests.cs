using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpProjectQueryTests
{
    [AvaloniaFact]
    public async Task InactiveTimelineQueriesReadCommittedUnsavedStateAndNeverChangeSelection()
    {
        var child = Child();
        var parent = Parent(child);
        await using var fixture = new McpStudioFixture(parent);
        var timelineId = child.TimelineId;
        var clip = Assert.Single(child.Sequence.Tracks[1].Clips);
        var studio = fixture.Studio;
        var edited = studio.Document with
        {
            Timelines = studio.Document.Timelines.Select(t => t.Id != timelineId ? t : t with
            {
                Sequence = t.Sequence with
                {
                    Tracks = [t.Sequence.Tracks[0], t.Sequence.Tracks[1] with { Clips = [clip with { Text = new("Unsaved") }] }]
                }
            }).ToArray()
        };
        studio.Edit(edited);
        var revision = studio.Revision;
        var project = await fixture.InvokeAsync("get_project", new { });
        Assert.True(project.GetProperty("hasUnsavedChanges").GetBoolean());
        Assert.Equal(parent.TimelineId, project.GetProperty("timelineId").GetGuid());
        var lines = (await fixture.InvokeAsync("list_timelines", new { })).GetProperty("timelines").EnumerateArray().ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Equal(parent.TimelineId, lines.Single(t => !t.GetProperty("active").GetBoolean()).GetProperty("parents")[0].GetGuid());
        var read = await fixture.InvokeAsync("get_timeline", new { timelineId });
        Assert.Equal(1001, read.GetProperty("frameRate").GetProperty("denominator").GetInt32());
        Assert.True(read.GetProperty("tracks")[1].GetProperty("effectiveLock").GetBoolean());
        Assert.False(read.GetProperty("active").GetBoolean());
        var trackId = child.Sequence.Tracks[1].Id;
        var included = await fixture.InvokeAsync("list_clips", new { timelineId, trackId, start = 0, end = 2 });
        Assert.Equal(clip.Id, included.GetProperty("clips")[0].GetProperty("clipId").GetGuid());
        var excluded = await fixture.InvokeAsync("list_clips", new { timelineId, trackId, start = clip.End });
        Assert.Empty(excluded.GetProperty("clips").EnumerateArray());
        var info = await fixture.InvokeAsync("get_clip", new { timelineId, clipId = clip.Id });
        Assert.Equal("Unsaved", info.GetProperty("text").GetProperty("content").GetString());
        Assert.Equal(clip.End, info.GetProperty("sourceOut").GetDouble());
        Assert.Equal(revision, studio.Revision);
        Assert.Equal(parent.TimelineId, studio.Document.TimelineId);
        Assert.True(studio.Modified);
        var disk = ProjectStore.Open(studio.File!.Path).Document;
        Assert.Equal("On disk", disk.Timelines.Single(t => t.Id == timelineId).Sequence.Tracks[1].Clips[0].Text!.Content);
    }

    [AvaloniaFact]
    public async Task CursorsCannotCrossQueriesProjectsOrRevisions()
    {
        await using var fixture = new McpStudioFixture(Parent(Child()));
        var timelineId = fixture.Studio.Document.TimelineId;
        var first = await fixture.InvokeAsync("list_clips", new { timelineId, limit = 1 });
        var cursor = first.GetProperty("nextCursor").GetString();
        var second = await fixture.InvokeAsync("list_clips", new { timelineId, cursor, limit = 1 });
        Assert.NotEqual(first.GetProperty("clips")[0].GetProperty("clipId").GetGuid(),
            second.GetProperty("clips")[0].GetProperty("clipId").GetGuid());
        var wrongKind = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("list_assets", new { cursor }));
        Assert.Equal("stale_cursor", wrongKind.Code);
        var changedFilter = await Assert.ThrowsAsync<McpFailure>(() =>
            fixture.InvokeAsync("list_clips", new { timelineId, cursor, start = .5 }));
        Assert.Equal("stale_cursor", changedFilter.Code);
        fixture.Studio.Edit(fixture.Studio.Document with { Name = "A new revision" });
        var stale = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("list_clips", new { timelineId, cursor }));
        Assert.Equal("stale_cursor", stale.Code);
    }

    [AvaloniaFact]
    public async Task MissingAssetsAndStyleReferencesReportEachNestedUseIndependently()
    {
        var style = new ProjectResource(Guid.NewGuid(), "Assets/Title.nvstyle", "{}");
        var media = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png"), true);
        var child = Child(style.Id) with { Assets = [media], Resources = [style] };
        var parent = Parent(child);
        await using var fixture = new McpStudioFixture(parent);
        var offline = await fixture.InvokeAsync("list_assets", new { missing = true, folder = "Assets", kind = "image" });
        var asset = Assert.Single(offline.GetProperty("assets").EnumerateArray());
        Assert.Equal(media.Id, asset.GetProperty("assetId").GetGuid());
        Assert.Equal("linked", asset.GetProperty("referenceType").GetString());
        var project = await fixture.InvokeAsync("list_assets", new { folderId = AssetFolders.Root, kind = "textStyle" });
        Assert.Equal(style.Id, Assert.Single(project.GetProperty("assets").EnumerateArray()).GetProperty("assetId").GetGuid());
        var result = await fixture.InvokeAsync("list_references", new { assetId = style.Id });
        var usages = result.GetProperty("references").EnumerateArray().ToArray();
        Assert.Equal(3, usages.Length);
        Assert.Single(usages, row => row.GetProperty("timelineId").GetGuid() == child.TimelineId);
        var paths = usages.Where(row => row.GetProperty("timelineId").GetGuid() == parent.TimelineId)
            .Select(row => row.GetProperty("instancePath")[0].GetGuid()).Order();
        Assert.Equal(parent.Sequence.Tracks[0].Clips.Select(c => c.Id).Order(), paths);
        var references = await fixture.InvokeAsync("list_references", new { timelineId = child.TimelineId });
        Assert.Equal(2, references.GetProperty("references").GetArrayLength());
        var invalid = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("list_references", new { assetId = Guid.NewGuid() }));
        Assert.Equal("invalid_reference", invalid.Code);
    }

    private static ProjectDocument Child(Guid? style = null)
    {
        var root = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Locked = true };
        var text = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = new("On disk") { StyleId = style } };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { ParentId = root.Id, Clips = [text] };
        return TimelineFiles.Prepare(new("", new("Child", 1920, 1080, new(30000, 1001)))).Document with
        {
            Sequence = new() { Tracks = [root, track] }
        };
    }

    private static ProjectDocument Parent(ProjectDocument child)
    {
        var instance = new Clip(Guid.NewGuid(), "Child", ClipKind.Composition, 0, 1) { CompositionId = child.TimelineId };
        var other = instance with { Id = Guid.NewGuid(), Start = 1 };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [instance, other] };
        return TimelineFiles.Create(child, "Parent") with { Sequence = new() { Tracks = [track] } };
    }
}
