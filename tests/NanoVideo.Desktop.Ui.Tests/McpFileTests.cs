using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpFileTests
{
    [AvaloniaFact]
    public async Task RecoveryStateStopsConflictingSaveAndStructuralJobsWithoutLosingHistory()
    {
        await using var app = new McpStudioFixture();
        var file = app.Studio.File!;
        var manifest = Path.GetFileName(file.Path);
        var timeline = file.Document.Timelines[0].Path;
        var original = File.ReadAllBytes(file.Path);
        var stage = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, $".nv-write-{Guid.NewGuid():N}")).FullName;
        File.WriteAllText(Path.Combine(stage, "pending.json"), JsonSerializer.Serialize(new
        {
            Targets = new[] { timeline, manifest }, Committed = new[] { timeline, manifest },
            Restored = new[] { manifest }, Remaining = new[] { timeline }
        }));
        var error = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("project_save", new { }));
        Assert.Equal("recovery_required", error.Code);
        var details = error.Details!.Value;
        Assert.Equal(stage, details.GetProperty("recoveryDirectory").GetString());
        Assert.Equal(2, details.GetProperty("committedPaths").GetArrayLength());
        Assert.Equal(file.Path, details.GetProperty("restoredPaths")[0].GetString());
        Assert.Equal(Path.GetFullPath(timeline, file.DirectoryPath), details.GetProperty("remainingPaths")[0].GetString());
        var job = await app.JobAsync("timeline_create", new { name = "Blocked" }, "recovery_required");
        Assert.True(JsonElement.DeepEquals(details, job.GetProperty("details")));
        var timelinePath = Path.GetFullPath(timeline, file.DirectoryPath);
        var oldBytes = File.ReadAllBytes(timelinePath);
        File.AppendAllText(timelinePath, " ");
        var interrupted = await app.JobAsync("timeline_create", new { name = "Pending" }, "recovery_required");
        Assert.True(JsonElement.DeepEquals(details, interrupted.GetProperty("details")));
        Assert.Equal(oldBytes.Length + 1, new FileInfo(timelinePath).Length);
        File.WriteAllBytes(timelinePath, oldBytes);
        Assert.Null(app.Studio.Edits.Peek(null, true));
        Assert.Equal(original, File.ReadAllBytes(file.Path));
        Assert.True(Directory.Exists(stage));
        Directory.Move(stage, Path.Combine(app.Root, "Reviewed"));
        await app.JobAsync("timeline_create", new { name = "After review" });
        Assert.Equal(2, app.Studio.Document.Timelines.Length);
    }

    [AvaloniaFact]
    public async Task MediaJobsRejectExternalLinksBeforeWriting()
    {
        await using var app = new McpStudioFixture();
        var path = Image(app, "external", SKColors.Blue);
        await app.JobAsync("import_media", new { path, mode = "link" }, "invalid_arguments");
        Assert.Empty(app.Studio.Document.Assets);
        await app.JobAsync("import_media", new { path });
        var asset = Assert.Single(app.Studio.Document.Assets);
        await app.JobAsync("relink_media", new { assetId = asset.Id, path, mode = "link" }, "invalid_arguments");
        Assert.Equal(asset, Assert.Single(app.Studio.Document.Assets));
        Assert.NotEqual(path, AssetCatalog.Resolve(app.Studio.File!, asset));
    }

    [AvaloniaFact]
    public async Task CopyRelinkUndoAndReopenPreserveTheClipAndOriginals()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var a = Image(app, "first", SKColors.Red);
        var b = Image(app, "next", SKColors.Blue);
        var imported = await app.JobAsync("import_media", new { path = a, mode = "copy" });
        var id = imported.GetProperty("assets")[0].GetProperty("assetId").GetGuid();
        var firstPath = AssetCatalog.Resolve(studio.File!, Assert.Single(studio.Document.Assets));
        Assert.NotEqual(a, firstPath);
        Assert.True(File.Exists(firstPath + ".meta"));
        await app.ApplyAsync([
            new { op = "track_add", tempId = "track", name = "Visual" },
            new { op = "clip_insert", trackId = "track", assetId = id, start = new { frame = 0 }, duration = new { frame = 8 } }
        ]);
        var clip = Assert.Single(Assert.Single(studio.Document.Sequence.Tracks).Clips);
        var conflict = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("undo",
            new { scope = new { kind = "project" }, expectedEditId = imported.GetProperty("editId").GetGuid() }));
        Assert.Equal("history_conflict", conflict.Code);
        Assert.True(File.Exists(firstPath));
        var relink = await app.JobAsync("relink_media", new { assetId = id, path = b });
        var undo = new { scope = new { kind = "project" }, expectedEditId = relink.GetProperty("editId").GetGuid() };
        var replacement = AssetCatalog.Resolve(studio.File!, Assert.Single(studio.Document.Assets));
        Assert.True(File.Exists(replacement));
        Assert.False(File.Exists(firstPath));
        Assert.Equal(clip, Assert.Single(studio.Document.Sequence.Tracks[0].Clips));
        await app.InvokeAsync("undo", undo);
        Assert.True(File.Exists(firstPath));
        Assert.False(File.Exists(replacement));
        await app.InvokeAsync("redo", undo);
        await studio.SaveProjectAsync();
        var current = ProjectStore.Open(studio.File!.Path);
        Assert.Equal(id, Assert.Single(current.Document.Assets).Id);
        Assert.Equal(replacement, AssetCatalog.Resolve(current, current.Document.Assets[0]));
        Assert.Equal(id, current.Document.Sequence.Tracks[0].Clips[0].AssetId);
        Assert.True(File.Exists(a));
        Assert.True(File.Exists(b));
    }

    [AvaloniaFact]
    public async Task ImportedCopiesAreIndependentAndUndoRestoresBothDataAndMetadata()
    {
        await using var app = new McpStudioFixture();
        var path = Image(app, "original", SKColors.SkyBlue);
        var studio = app.Studio;
        var preview = await app.JobAsync("import_media", new { paths = new[] { path, path }, dryRun = true });
        var target = Path.Combine(studio.File!.DirectoryPath, preview.GetProperty("createdFiles")[0].GetString()!);
        Assert.False(File.Exists(target));
        Assert.Empty(studio.Document.Assets);
        var receipt = await app.JobAsync("import_media", new { paths = new[] { path, path } });
        var id = receipt.GetProperty("assets")[0].GetProperty("assetId").GetGuid();
        var again = await app.JobAsync("import_media", new { path = target });
        Assert.True(again.GetProperty("assets")[0].GetProperty("reused").GetBoolean());
        Assert.Single(studio.Document.Assets);
        Assert.True(File.Exists(target + ".meta"));
        var bytes = File.ReadAllBytes(path);
        File.Delete(path);
        var undo = new { scope = new { kind = "project" }, expectedEditId = receipt.GetProperty("editId").GetGuid() };
        await app.InvokeAsync("undo", undo);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".meta"));
        await app.InvokeAsync("redo", undo);
        await studio.SaveProjectAsync();
        Assert.Equal(id, Assert.Single(ProjectStore.Open(studio.File.Path).Document.Assets).Id);
        Assert.Equal(bytes, File.ReadAllBytes(target));
        Assert.True(File.Exists(target + ".meta"));
    }

    [AvaloniaFact]
    public async Task TimelineFilesStayIndependentAndActivationIsExplicit()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var original = studio.Document.TimelineId;
        var proposal = await app.JobAsync("timeline_create", new { name = "Empty", dryRun = true });
        Assert.False(File.Exists(proposal.GetProperty("path").GetString()));
        var create = await app.JobAsync("timeline_create", new { name = "Empty" });
        Assert.Equal(original, studio.Document.TimelineId);
        Assert.True(File.Exists(create.GetProperty("path").GetString()));
        await app.ApplyAsync([
            new { op = "track_add", name = "Title", tempId = "track" },
            new { op = "clip_insert", kind = "text", trackId = "track", duration = new { seconds = 2 },
                start = new { frame = 0 }, text = "A" }
        ]);
        var copy = new { timelineId = original, mode = "independent", name = "New" };
        await app.JobAsync("timeline_duplicate", copy, "unsaved_changes");
        await studio.SaveProjectAsync();
        var result = await app.JobAsync("timeline_duplicate", copy);
        var path = result.GetProperty("path").GetString()!;
        var cloneId = result.GetProperty("timelineId").GetGuid();
        Assert.NotEqual(original, cloneId);
        Assert.Equal(original, studio.Document.TimelineId);
        var clone = ProjectStore.Open(path);
        Assert.Equal(cloneId, clone.Document.TimelineId);
        Assert.NotEqual(studio.Document.Sequence.Tracks[0].Clips[0].Id, clone.Document.Sequence.Tracks[0].Clips[0].Id);
        var undo = new { scope = new { kind = "project" }, expectedEditId = result.GetProperty("editId").GetGuid() };
        await app.InvokeAsync("undo", undo);
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".meta"));
        Assert.Equal(2, ProjectStore.Open(studio.File!.Path).Document.Timelines.Length);
        await app.InvokeAsync("redo", undo);
        Assert.True(File.Exists(path));
        var clipId = clone.Document.Sequence.Tracks[0].Clips[0].Id;
        await app.ApplyAsync([new { op = "text_set", clipId, text = "B" }], new { kind = "timeline", timelineId = cloneId });
        Assert.Equal(original, studio.Document.TimelineId);
        Assert.Equal("A", studio.Document.Sequence.Tracks[0].Clips[0].Text!.Content);
        await studio.SaveProjectAsync();
        Assert.Equal("B", ProjectStore.Open(path).Document.Sequence.Tracks[0].Clips[0].Text!.Content);
    }

    [AvaloniaFact]
    public async Task RejectsCodeInvalidMediaAndUserChangesWithoutProjectWrites()
    {
        await using var app = new McpStudioFixture();
        var file = app.Studio.File!;
        var source = Image(app, "file", SKColors.Olive);
        var code = Path.Combine(app.Root, "not-media.cs");
        File.WriteAllText(code, "public sealed class Script {}");
        var invalid = Path.Combine(app.Root, "invalid.png");
        File.Copy(code, invalid);
        await app.JobAsync("import_media", new { paths = new[] { source, code }, mode = "copy" }, "invalid_reference");
        await app.JobAsync("import_media", new { path = invalid, mode = "copy" }, "invalid_reference");
        Assert.Empty(app.Studio.Document.Assets);
        Assert.Empty(Directory.GetFiles(file.DirectoryPath, "*.png", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetDirectories(file.DirectoryPath, ".nv-write-*"));
        var target = Path.Combine(file.DirectoryPath, file.Document.Timelines[0].Path);
        File.AppendAllText(target, " ");
        await app.JobAsync("timeline_create", new { name = "After" }, "external_changes");
        Assert.Single(app.Studio.Document.Timelines);
        Assert.Null(app.Studio.Edits.Peek(null, true));
    }

    internal static string Image(McpStudioFixture app, string name, SKColor color)
    {
        var path = Path.Combine(app.Root, name + ".png");
        using var bitmap = new SKBitmap(96, 54);
        bitmap.Erase(color);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, png.ToArray());
        return path;
    }
}
