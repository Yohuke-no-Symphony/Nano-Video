using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpOutputTests
{
    [AvaloniaFact]
    public async Task QuarterRasterDoesNotChangePngOrVerifiedVideoAtTheFirstMiddleAndLastFrames()
    {
        var media = Directory.CreateTempSubdirectory("nv-mcp-output-");
        try
        {
            var input = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(media.FullName, "test.mkv"));
            await InspectorFixtures.MakeVideo(input.Path, true);
            var clip = new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, 3) { AssetId = input.Id };
            var sequence = new TimelineSequence { Tracks = [new(Guid.NewGuid(), "Film", TrackKind.Standard) { Clips = [clip] }] };
            const double PERIOD = 1001d / 30000;
            await using var app = new McpStudioFixture(new ProjectDocument("Picture", 1920, 1080, new(30000, 1001))
            {
                Sequence = sequence, Assets = [input], Range = new(6 * PERIOD, 18 * PERIOD, true),
                Export = new(DecodeMode: HardwareMode.Cpu)
            });
            var studio = app.Studio;
            var timelineId = studio.Document.TimelineId;
            var original = studio.Revision;
            var history = studio.Edits.Peek(timelineId, true);
            var transport = Assert.IsType<PlaybackViewModel>(Assert.IsType<PreviewPanel>(
                studio.Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content).DataContext);
            transport.SelectQuality(PreviewQuality.Quarter);
            var token = TestContext.Current.CancellationToken;
            using var pipeline = await FramePipeline.LoadAsync(studio.File!, token, decodeMode: HardwareMode.Cpu);
            var divisor = new AdaptivePreview().Select(transport.Quality, true, false, pipeline.CanScalePreview);
            var profile = new PreviewRender(divisor);
            var draw = await pipeline.EvaluatePreviewAsync(new(6, studio.Document.FrameRate), token, profile);
            using var preview = new SKBitmap(1920, 1080);
            using var canvas = new SKCanvas(preview);
            draw(canvas);
            Assert.Equal(4, profile.Divisor);
            Assert.True(profile.ProxyHits + profile.ProxyMisses > 0);
            var path = Path.Combine(app.Root, "Video.mp4");
            var video = await app.JobAsync("export_video", new
            {
                timelineId, outputPath = path, options = new { codec = "h264", encodeMode = "cpu" }
            });
            Assert.True(video.GetProperty("verified").GetBoolean());
            Assert.True(video.GetProperty("hasAudio").GetBoolean());
            Assert.Equal(12, video.GetProperty("frameCount").GetInt32());
            Assert.Equal("libx264", video.GetProperty("encoderBackend").GetString());
            Assert.Equal(original, video.GetProperty("frozenRevision").GetInt64());
            using var result = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
            Assert.Equal((1920, 1080, true), (result.Width, result.Height, result.HasAudio));
            Assert.InRange(result.DurationSeconds.TotalSeconds, 11.99 * PERIOD, 12.1 * PERIOD);
            var indices = new[] { 0, 6, 11 };
            foreach (var index in indices)
            {
                var png = Path.Combine(app.Root, $"Frame{index}.png");
                var image = await app.JobAsync("render_frame", new { timelineId, outputPath = png, frame = index });
                Assert.Equal(index, image.GetProperty("frame").GetInt32());
                Assert.Equal((index + 6) * PERIOD, image.GetProperty("sourceSeconds").GetDouble(), 7);
                using var decoded = SKBitmap.Decode(png);
                Assert.Equal((1920, 1080), (decoded.Width, decoded.Height));
                var full = await pipeline.EvaluateAsync(new(index, studio.Document.FrameRate), token);
                using var reference = new SKBitmap(1920, 1080);
                using (var paint = new SKCanvas(reference))
                {
                    full(paint);
                }
                Assert.True(reference.GetPixelSpan().SequenceEqual(decoded.GetPixelSpan()));
            }
            transport.SelectQuality(PreviewQuality.Full);
            // Use the same BT.709, 4:2:0 and lossy codec path for both decodes to isolate the effect of preview quality.
            var referenceMovie = Path.Combine(app.Root, "Reference.mp4");
            await app.JobAsync("export_video", new
            {
                timelineId, outputPath = referenceMovie, options = new { codec = "h264", encodeMode = "cpu" }
            });
            using var comparison = await VideoSource.OpenAsync(referenceMovie, mode: HardwareMode.Cpu);
            foreach (var index in indices)
            {
                var time = (index + .01) * PERIOD;
                var quarterPixels = await result.GetFrameAsync(time);
                var fullPixels = await comparison.GetFrameAsync(time);
                Assert.True(quarterPixels.Bgra.AsSpan().SequenceEqual(fullPixels.Bgra));
            }
            var fullPath = Path.Combine(app.Root, "Full.png");
            await app.JobAsync("render_frame", new { timelineId, outputPath = fullPath, frame = 6 });
            Assert.Equal(File.ReadAllBytes(Path.Combine(app.Root, "Frame6.png")), File.ReadAllBytes(fullPath));
            await app.JobAsync("render_frame", new { timelineId, outputPath = fullPath, frame = 0 }, "output_exists");
            await app.JobAsync("render_frame", new { timelineId, outputPath = Path.Combine(app.Root, "Past.png"), frame = 12 }, "invalid_time");
            Assert.Equal(original, studio.Revision);
            Assert.Equal(history, studio.Edits.Peek(timelineId, true));
            Assert.Equal(HardwareMode.Auto, studio.Document.Export.EncodeMode);
        }
        finally
        {
            media.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task VersionOwnershipChecksAndFrozenDesignSurviveSubsequentManualEdits()
    {
        await using var app = new McpStudioFixture(Shapes());
        var studio = app.Studio;
        var file = studio.File!;
        var timelineId = file.Document.TimelineId;
        var version = await new ProjectVersions(file).SaveAsync(ProjectVersions.OutputReference(timelineId));
        var list = await app.InvokeAsync("list_output_versions", new { timelineId });
        var row = Assert.Single(list.GetProperty("versions").EnumerateArray());
        Assert.True(row.GetProperty("available").GetBoolean());
        Assert.Equal(version.Id, row.GetProperty("versionId").GetString());
        var outputPath = Path.Combine(app.Root, "Before.png");
        var request = app.Request("render_frame", new { timelineId, outputPath, frame = 0 });
        var jobId = (await app.Automation.InvokeAsync(request)).Data.GetProperty("jobId").GetGuid();
        await WaitUntilWorkerStarts(app, jobId);
        var originalRevision = studio.Revision;
        var id = studio.Document.Sequence.Tracks[0].Clips[0].Id;
        studio.Edit(studio.Document with
        {
            Sequence = TimelineProperties.ChangeClip(studio.Document.Sequence, id, c => c with { Shape = new() { Fill = 0xFF0000FF } })
        });
        var done = await app.WaitJobAsync(jobId);
        Assert.True(done.GetProperty("state").GetString() == "succeeded", done.GetRawText());
        Assert.Equal(originalRevision, done.GetProperty("result").GetProperty("frozenRevision").GetInt64());
        var after = Path.Combine(app.Root, "After.png");
        await app.JobAsync("render_frame", new { timelineId, outputPath = after, frame = 0 });
        var pinned = Path.Combine(app.Root, "Pinned.png");
        await app.JobAsync("render_frame", new { timelineId, outputPath = pinned, frame = 0, versionId = version.Id });
        using var oldImage = SKBitmap.Decode(outputPath);
        using var newImage = SKBitmap.Decode(after);
        Assert.Equal(SKColors.Red, oldImage.GetPixel(160, 90));
        Assert.Equal(SKColors.Blue, newImage.GetPixel(160, 90));
        Assert.Equal(File.ReadAllBytes(outputPath), File.ReadAllBytes(pinned));
        await app.JobAsync("render_frame", new { timelineId, outputPath = Path.Combine(app.Root, "No.png"),
            frame = 0, versionId = "missing" }, "invalid_reference");
    }

    [AvaloniaFact]
    public async Task QueuedCancellationAndCompetingOutputNeverPublishAnIncompleteFile()
    {
        await using var app = new McpStudioFixture(Shapes());
        var timelineId = app.Studio.Document.TimelineId;
        var tasks = app.Host.Tasks;
        tasks.MaximumConcurrentTasks = 1;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = tasks.Submit(new StudioTask("Hold", _ => release.Task));
        var cancelled = Path.Combine(app.Root, "Cancelled.png");
        try
        {
            var queued = await app.InvokeAsync("render_frame", new { timelineId, outputPath = cancelled, frame = 0 });
            var jobId = queued.GetProperty("jobId").GetGuid();
            var answer = await app.InvokeAsync("cancel_job", new { jobId });
            Assert.True(answer.GetProperty("accepted").GetBoolean());
            Assert.Equal("cancelled", (await app.WaitJobAsync(jobId)).GetProperty("state").GetString());
        }
        finally
        {
            release.SetResult();
            await blocker.Completion;
        }
        var path = Path.Combine(app.Root, "Occupied.mp4");
        var active = await app.InvokeAsync("export_video", new { timelineId, outputPath = path });
        var job = active.GetProperty("jobId").GetGuid();
        await WaitUntilWorkerStarts(app, job);
        await File.WriteAllTextAsync(path, "Other application");
        var failed = await app.WaitJobAsync(job);
        Assert.Equal("output_exists", failed.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("Other application", File.ReadAllText(path));
        Assert.False(File.Exists(cancelled));
        Assert.Empty(Directory.GetDirectories(app.Root, ".nanovideo-*"));
    }

    private static ProjectDocument Shapes()
    {
        var clip = new Clip(Guid.NewGuid(), "Red", ClipKind.Shape, 0, 1) { Shape = new() { Fill = 0xFFFF0000 } };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        return new("Film", 320, 180, new(30)) { Sequence = new() { Tracks = [track] }, Export = new(EncodeMode: HardwareMode.Cpu) };
    }

    internal static async Task WaitUntilWorkerStarts(McpStudioFixture app, Guid jobId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (Directory.GetDirectories(app.Root, ".nanovideo-*").Length == 0)
        {
            var state = await app.InvokeAsync("get_job", new { jobId });
            Assert.True(state.GetProperty("state").GetString() is "queued" or "running", state.GetRawText());
            await Task.Delay(5, timeout.Token);
        }
    }
}
