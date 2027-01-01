using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpOutputSafetyTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-output-safe-");

    [AvaloniaFact]
    public async Task ConflictingVariantOnlyBlocksTheAffectedTimeline()
    {
        var (file, change) = await VariantReviewProject.CreateAsync(root.FullName);
        await using var app = new McpStudioFixture(existing: file);
        var original = app.Studio.Document.TimelineId;
        var path = Path.Combine(app.Root, "Variant.png");
        var problem = await app.JobAsync("render_frame", new { timelineId = change.VariantId, outputPath = path, frame = 0 },
            "version_conflict");
        Assert.Contains(change.VariantId.ToString(), problem.GetRawText());
        Assert.False(File.Exists(path));
        var source = file.Document.Timelines.Single(t => t.Id == change.VariantId).Variant!.SourceId;
        var frame = await app.JobAsync("render_frame", new { timelineId = source, outputPath = path, frame = 0 });
        Assert.True(frame.GetProperty("verified").GetBoolean());
        Assert.Equal(source, frame.GetProperty("timelineId").GetGuid());
        Assert.Equal(original, app.Studio.Document.TimelineId);
    }

    [AvaloniaFact]
    public async Task RevokingCodeBeforePublicationDiscardsTheRunningExport()
    {
        var file = ComponentProbeProject.Create(root.FullName);
        await using var app = new McpStudioFixture(existing: file, trustFixture: true);
        var path = Path.Combine(app.Root, "Revoked.mp4");
        var timelineId = app.Studio.Document.TimelineId;
        var reply = await app.InvokeAsync("export_video", new { timelineId, outputPath = path });
        var id = reply.GetProperty("jobId").GetGuid();
        await McpOutputTests.WaitUntilWorkerStarts(app, id);
        var revoke = app.Studio.Window.MenuBar.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
            .Single(item => Equals(item.Header, UiLanguage.Get("Revoke")));
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(revoke.Command).ExecuteAsync(null);
        Assert.False(app.Studio.OutputTrusted);
        var result = await app.WaitJobAsync(id);
        Assert.Equal("failed", result.GetProperty("state").GetString());
        Assert.Equal("script_untrusted", result.GetProperty("error").GetProperty("code").GetString());
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetDirectories(app.Root, ".nanovideo-*"));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingOrCancellingOneActiveExportDoesNotInterruptAnotherWindow(bool close)
    {
        var layer = new Clip(Guid.NewGuid(), "Picture", ClipKind.Shape, 0, 8) { Shape = new() };
        var document = new ProjectDocument("A", 1280, 720, new(60))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [layer] }] },
            Export = new(EncodeMode: HardwareMode.Cpu)
        };
        await using var app = new McpStudioFixture(document);
        app.Host.Tasks.MaximumConcurrentTasks = 2;
        var second = new StudioController(App.CreateMainWindow(), app.Host);
        second.Attach(ProjectCreationService.Create(root.FullName, document with { Name = "B", Range = new(0, .2) }));
        second.Window.Show();
        var cancelled = Path.Combine(app.Root, "A.mp4");
        var successful = Path.Combine(app.Root, "B.mp4");
        var primary = await app.InvokeAsync("export_video", new { timelineId = app.Studio.Document.TimelineId,
            outputPath = cancelled });
        var job = primary.GetProperty("jobId").GetGuid();
        await McpOutputTests.WaitUntilWorkerStarts(app, job);
        var other = await app.InvokeAsync("export_video", new { projectId = second.ProjectId, expectedRevision = second.Revision,
            timelineId = second.Document.TimelineId, outputPath = successful });
        if (close)
        {
            Assert.True(await app.Studio.RequestCloseAsync(UnsavedPolicy.Discard));
        }
        else
        {
            var answer = await app.InvokeAsync("cancel_job", new { jobId = job });
            Assert.True(answer.GetProperty("accepted").GetBoolean());
        }
        var first = await app.WaitJobAsync(job);
        Assert.Equal("cancelled", first.GetProperty("state").GetString());
        var last = await app.WaitJobAsync(other.GetProperty("jobId").GetGuid());
        Assert.True(last.GetProperty("state").GetString() == "succeeded", last.GetRawText());
        Assert.Equal(12, last.GetProperty("result").GetProperty("frameCount").GetInt32());
        Assert.True(File.Exists(successful));
        Assert.False(File.Exists(cancelled));
        Assert.Empty(Directory.GetDirectories(app.Root, ".nanovideo-*"));
    }

    public void Dispose() => root.Delete(true);
}
