using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpProjectLifecycleTests
{
    [AvaloniaFact]
    public async Task ExpiringAReceiptRejectsReplayWithoutReopeningOrClosingAnyWindow()
    {
        await using var fixture = new McpStudioFixture();
        var api = fixture.Automation;
        var request = fixture.Request("project_close", new { });
        var receipt = await api.InvokeAsync(request);
        var welcome = Assert.Single(api.GetRegistration().Windows);
        api.Prune(DateTimeOffset.UtcNow.AddHours(23));
        Assert.True(JsonElement.DeepEquals(receipt.Data, (await api.InvokeAsync(request)).Data));
        api.Prune(DateTimeOffset.UtcNow.AddHours(25));
        var expired = await Assert.ThrowsAsync<McpFailure>(() => api.InvokeAsync(request));
        Assert.Equal("result_unknown", expired.Code);
        var changed = request with { Name = "project_save" };
        Assert.Equal("request_conflict", (await Assert.ThrowsAsync<McpFailure>(() => api.InvokeAsync(changed))).Code);
        Assert.Empty(fixture.Host.Sessions);
        Assert.Equal(welcome.WindowId, Assert.Single(api.GetRegistration().Windows).WindowId);
    }

    [AvaloniaFact]
    public async Task CreatingProjectsRejectsMasterAudioBeforeWritingOrOpeningAWindow()
    {
        await using var fixture = new McpStudioFixture();
        var audio = Path.Combine(fixture.Root, "sound.wav");
        SourceTestAudio.Write(audio, 4800, _ => (0, 0));
        var create = Command("project_create", new
        {
            fixture.Host.InstanceId, mode = "new", parentDirectory = fixture.Root,
            name = "Silent", requestId = Guid.NewGuid(), masterAudio = audio
        });
        var failure = await Assert.ThrowsAsync<McpFailure>(() => fixture.Automation.InvokeAsync(create));
        Assert.Equal("invalid_arguments", failure.Code);
        Assert.Contains("masterAudio", failure.Message);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Silent")));
        Assert.Same(fixture.Studio, Assert.Single(fixture.Host.Sessions));
    }

    [AvaloniaFact]
    public async Task CreatingProjectsRejectsTheRemovedLinkAudioOption()
    {
        await using var fixture = new McpStudioFixture();
        var create = Command("project_create", new
        {
            fixture.Host.InstanceId, mode = "new", parentDirectory = fixture.Root,
            name = "External", requestId = Guid.NewGuid(), linkAudio = true
        });
        var failure = await Assert.ThrowsAsync<McpFailure>(() => fixture.Automation.InvokeAsync(create));
        Assert.Equal("invalid_arguments", failure.Code);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "External")));
        Assert.Same(fixture.Studio, Assert.Single(fixture.Host.Sessions));
    }

    [AvaloniaFact]
    public async Task CloseReturnsToWelcomeAndNewSessionReplaysOnlyTheOriginalReceipt()
    {
        await using var fixture = new McpStudioFixture();
        var api = fixture.Automation;
        var studio = fixture.Studio;
        var oldId = studio.ProjectId;
        var oldFile = studio.File!.Path;
        var close = fixture.Request("project_close", new { });
        var closed = (await api.InvokeAsync(close)).Data;
        Assert.True(closed.GetProperty("closed").GetBoolean());
        Assert.True(closed.GetProperty("welcome").GetBoolean());
        Assert.Empty(fixture.Host.Sessions);
        var home = Assert.Single(api.GetRegistration().Windows);
        Assert.Null(home.ProjectId);
        Assert.Equal(home.WindowId, closed.GetProperty("welcomeWindowId").GetGuid());
        var create = Command("project_create", new
        {
            fixture.Host.InstanceId, home.WindowId, mode = "current", parentDirectory = fixture.Root,
            name = "Created", requestId = Guid.NewGuid()
        });
        var created = (await api.InvokeAsync(create)).Data;
        var current = Assert.Single(fixture.Host.Sessions);
        Assert.Equal(current.ProjectId, created.GetProperty("projectId").GetGuid());
        Assert.NotEqual(oldId, current.ProjectId);
        Assert.Equal("Created", current.Document.Name);
        Assert.True(File.Exists(created.GetProperty("path").GetString()));
        Assert.True(JsonElement.DeepEquals(created, (await api.InvokeAsync(create)).Data));
        Assert.True(JsonElement.DeepEquals(closed, (await api.InvokeAsync(close)).Data));
        Assert.Same(current, Assert.Single(fixture.Host.Sessions));
        var conflict = Command("project_open", new
        {
            fixture.Host.InstanceId, mode = "new", path = oldFile,
            requestId = create.Arguments.GetProperty("requestId").GetGuid()
        });
        Assert.Equal("request_conflict", (await Assert.ThrowsAsync<McpFailure>(() => api.InvokeAsync(conflict))).Code);
        var stale = Command("project_save", new { projectId = oldId, requestId = Guid.NewGuid(), expectedRevision = 1 });
        Assert.Equal("project_not_open", (await Assert.ThrowsAsync<McpFailure>(() => api.InvokeAsync(stale))).Code);
        var invalidWelcome = Command("project_open", new
        {
            fixture.Host.InstanceId, home.WindowId, mode = "current", path = oldFile, requestId = Guid.NewGuid()
        });
        Assert.Equal("project_not_open", (await Assert.ThrowsAsync<McpFailure>(() => api.InvokeAsync(invalidWelcome))).Code);
    }

    [AvaloniaFact]
    public async Task ReplaceAndSaveAsRespectUnsavedStateAndSessionIdentity()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        var original = studio.File!;
        var previousSession = studio.ProjectId;
        var replacement = ProjectCreationService.Create(fixture.Root, ProjectDocument.CreateDefault("New"));
        studio.Edit(studio.Document with { Name = "Keep edits" });
        var invalid = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("project_open",
            new { fixture.Host.InstanceId, studio.WindowId, mode = "current", replacement.Path }));
        Assert.Equal("unsaved_changes", invalid.Code);
        Assert.Equal(previousSession, studio.ProjectId);
        Assert.Equal("Keep edits", studio.Document.Name);
        var noClose = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("project_close", new { }));
        Assert.Equal("unsaved_changes", noClose.Code);
        Assert.True(studio.Window.IsVisible);
        var target = new { fixture.Host.InstanceId, studio.WindowId, mode = "current", replacement.Path, unsavedChanges = "save" };
        var opened = await fixture.InvokeAsync("project_open", target);
        Assert.Equal("Keep edits", ProjectStore.Open(original.Path).Document.Name);
        Assert.Equal(opened.GetProperty("projectId").GetGuid(), studio.ProjectId);
        Assert.NotEqual(previousSession, studio.ProjectId);
        Assert.Equal("New", studio.Document.Name);
        var secondSession = studio.ProjectId;
        var occupied = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("project_save_as",
            new { parentDirectory = fixture.Root, name = "New" }));
        Assert.Equal("output_exists", occupied.Code);
        Assert.Equal(secondSession, studio.ProjectId);
        studio.Edit(studio.Document with { Width = 1010 });
        var copy = await fixture.InvokeAsync("project_save_as", new { parentDirectory = fixture.Root, name = "Copy" });
        Assert.NotEqual(secondSession, studio.ProjectId);
        Assert.Equal(opened.GetProperty("windowId").GetGuid(), copy.GetProperty("windowId").GetGuid());
        Assert.Equal(1010, ProjectStore.Open(copy.GetProperty("path").GetString()!).Document.Width);
        Assert.Equal(1920, ProjectStore.Open(replacement.Path).Document.Width);
        Assert.False(studio.Modified);
        Assert.Same(studio, Assert.Single(fixture.Host.Sessions));
    }

    [AvaloniaFact]
    public async Task NewWindowAndTimelineOpenResolveTheStoredProjectAndKeepFocusOutOfEdits()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        var originalId = studio.ProjectId;
        var other = ProjectCreationService.Create(fixture.Root, ProjectDocument.CreateDefault("Studio"));
        var rootTimeline = other.Document.TimelineId;
        other = ProjectStore.Persist(other with { Document = TimelineFiles.Create(other.Document, "Other") });
        var path = Path.Combine(other.DirectoryPath, other.Document.Timelines.Single(t => t.Id == rootTimeline).Path);
        var open = Command("project_open", new { fixture.Host.InstanceId, path, mode = "new", requestId = Guid.NewGuid() });
        var opened = (await fixture.Automation.InvokeAsync(open)).Data;
        Assert.Equal(2, fixture.Host.Sessions.Length);
        var second = fixture.Host.Sessions.Single(s => s.ProjectId != originalId);
        Assert.Equal(second.ProjectId, opened.GetProperty("projectId").GetGuid());
        Assert.Equal(rootTimeline, second.Document.TimelineId);
        Assert.Equal(other.Path, opened.GetProperty("path").GetString());
        second.Window.WindowState = WindowState.Minimized;
        var activate = Command("project_activate", new { second.ProjectId, requestId = Guid.NewGuid() });
        await fixture.Automation.InvokeAsync(activate);
        Assert.NotEqual(WindowState.Minimized, second.Window.WindowState);
        var revision = second.Revision;
        await fixture.InvokeAsync("timeline_activate", new
        {
            second.ProjectId, expectedRevision = revision, timelineId = other.Document.TimelineId
        });
        Assert.Equal(other.Document.TimelineId, second.Document.TimelineId);
        Assert.Equal(revision, second.Revision);
        var already = await fixture.InvokeAsync("project_open",
            new { fixture.Host.InstanceId, studio.WindowId, mode = "current", path });
        Assert.True(already.GetProperty("activated").GetBoolean());
        Assert.Equal(rootTimeline, second.Document.TimelineId);
        Assert.Equal(originalId, studio.ProjectId);
        Assert.Equal(2, fixture.Host.Sessions.Length);
    }

    [AvaloniaFact]
    public async Task SavingIncludesItsOwnVariantUpdateButRejectsSubsequentWritesAtTheInputRevision()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        var file = ProjectCreationService.Create(fixture.Root, ProjectDocument.CreateDefault("Variants"));
        var source = file.Document.TimelineId;
        var variant = await CompositionVariants.CreateAsync(file, source, "Alternate");
        studio.Attach(ProjectStore.Persist(file with { Document = TimelineFiles.Select(variant, source) }));
        var rate = new FrameRate(25);
        studio.Edit(studio.Document with { FrameRate = rate });
        var inputRevision = studio.Revision;
        var request = fixture.Request("project_save", new { });
        var stale = fixture.Request("project_save", new { });
        var saved = await fixture.Automation.InvokeAsync(request);
        Assert.Equal(inputRevision + 1, studio.Revision);
        Assert.Equal(studio.Revision, saved.Data.GetProperty("savedRevision").GetInt64());
        Assert.False(saved.Data.GetProperty("hasUnsavedChanges").GetBoolean());
        var reopened = ProjectStore.Open(file.Path);
        Assert.Equal(rate, reopened.Document.Timelines.Single(t => t.Id == variant.TimelineId).FrameRate);
        Assert.True(JsonElement.DeepEquals(saved.Data, (await fixture.Automation.InvokeAsync(request)).Data));
        var conflict = await Assert.ThrowsAsync<McpFailure>(() => fixture.Automation.InvokeAsync(stale));
        Assert.Equal("revision_conflict", conflict.Code);
    }

    [AvaloniaFact]
    public async Task SavingAStaleRevisionOrAnExternallyModifiedManifestKeepsBothCopies()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        var oldSave = fixture.Request("project_save", new { });
        studio.Edit(studio.Document with { Name = "Saved" });
        Assert.Equal("revision_conflict", (await Assert.ThrowsAsync<McpFailure>(() => fixture.Automation.InvokeAsync(oldSave))).Code);
        var saved = await fixture.InvokeAsync("project_save", new { });
        Assert.Equal(studio.Revision, saved.GetProperty("savedRevision").GetInt64());
        Assert.False(studio.Modified);
        studio.Edit(studio.Document with { Name = "In memory" });
        var manifest = studio.File!.Path;
        var external = File.ReadAllText(manifest).Replace("Saved", "External", StringComparison.Ordinal);
        File.WriteAllText(manifest, external);
        var changed = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("project_save", new { }));
        Assert.Equal("external_changes", changed.Code);
        Assert.Equal(external, File.ReadAllText(manifest));
        Assert.Equal("In memory", studio.Document.Name);
        Assert.True(studio.Modified);
        await fixture.InvokeAsync("project_close", new { unsavedChanges = "discard" });
        Assert.Empty(fixture.Host.Sessions);
        Assert.Equal(external, File.ReadAllText(manifest));
    }

    [AvaloniaFact]
    public async Task MissingMediaReportsTheTimelineThatReferencesAudioThroughItsGraph()
    {
        await using var fixture = new McpStudioFixture();
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/missing.wav");
        var graphId = Guid.NewGuid();
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Effect, 0, 2)
        {
            Generator = new(Guid.NewGuid(), graphId)
        };
        var file = ProjectCreationService.Create(fixture.Root, ProjectDocument.CreateDefault("Offline") with
        {
            Assets = [asset],
            Graphs = [new(graphId, "Reactive", new([new(Guid.NewGuid(), "Audio", "Input", 0, 0) { AssetId = asset.Id }], []))],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "FX", TrackKind.Standard) { Clips = [clip] }] }
        });
        var failure = await Assert.ThrowsAsync<McpFailure>(() => fixture.InvokeAsync("project_open",
            new { fixture.Host.InstanceId, fixture.Studio.WindowId, file.Path, mode = "current" }));
        Assert.Equal("missing_media", failure.Code);
        var missing = Assert.Single(failure.Details!.Value.GetProperty("missing").EnumerateArray());
        Assert.Equal(file.Document.TimelineId, Assert.Single(missing.GetProperty("timelineIds").EnumerateArray()).GetGuid());
    }

    [AvaloniaFact]
    public async Task OfflinePermissionIsBoundToTheReviewedManifestAndClient()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/missing.png");
        var file = ProjectCreationService.Create(fixture.Root, ProjectDocument.CreateDefault("Offline") with { Assets = [asset] });
        Task<JsonElement> Open(bool allow) => fixture.InvokeAsync("project_open",
            new { fixture.Host.InstanceId, studio.WindowId, file.Path, mode = "current", openWithoutMedia = allow });
        var first = await Assert.ThrowsAsync<McpFailure>(() => Open(false));
        Assert.Equal("missing_media", first.Code);
        var missing = Assert.Single(first.Details!.Value.GetProperty("missing").EnumerateArray());
        Assert.Equal(asset.Id, missing.GetProperty("assetId").GetGuid());
        Assert.Empty(missing.GetProperty("timelineIds").EnumerateArray());
        var other = fixture.Request("project_open",
            new { fixture.Host.InstanceId, studio.WindowId, file.Path, mode = "current", openWithoutMedia = true })
            with { ClientId = "other" };
        Assert.Equal("missing_media", (await Assert.ThrowsAsync<McpFailure>(() => fixture.Automation.InvokeAsync(other))).Code);
        File.AppendAllText(file.Path, " ");
        Assert.Equal("missing_media", (await Assert.ThrowsAsync<McpFailure>(() => Open(true))).Code);
        Assert.Equal("Studio", studio.Document.Name);
        Assert.Empty(studio.Window.OwnedWindows);
        var accepted = await Open(true);
        Assert.Equal(file.Path, accepted.GetProperty("path").GetString());
        Assert.Equal(asset.Id, Assert.Single(studio.Document.Assets).Id);
        Assert.Empty(studio.Window.OwnedWindows);
    }

    private static McpToolCall Command(string name, object args) =>
        new("local-test", name, JsonSerializer.SerializeToElement(args, McpJson.Options));
}
