using NanoVideo.Core.Projects;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal sealed partial class PublishedMcpProbe
{
    private async Task OutputsAsync(Guid projectId, Guid timelineId, long expectedRevision)
    {
        async Task<Guid> Start(string tool, string outputPath)
        {
            var request = new Dictionary<string, object?>
            {
                ["projectId"] = projectId, ["timelineId"] = timelineId, ["expectedRevision"] = expectedRevision,
                ["requestId"] = Guid.NewGuid(), ["outputPath"] = outputPath
            };
            if (tool == "render_frame")
            {
                request["frame"] = 45;
            }
            else
            {
                request["options"] = new { encodeMode = "cpu" };
            }
            var id = GuidOf(await Call(tool, request), "jobId");
            Assert.Equal(id, GuidOf(await Call(tool, request), "jobId"));
            return id;
        }
        var image = Path.Combine(root, "ending.png");
        var video = Path.Combine(root, "titles.mp4");
        var png = await Start("render_frame", image);
        var movie = await Start("export_video", video);
        Assert.True((await Job(png)).GetProperty("result").GetProperty("verified").GetBoolean());
        var output = (await Job(movie)).GetProperty("result");
        Assert.Equal(60, output.GetProperty("frameCount").GetInt32());
        Assert.True(output.GetProperty("verified").GetBoolean());
        var existing = await File.ReadAllBytesAsync(image, token);
        using var bitmap = SKBitmap.Decode(existing);
        Assert.Equal((1920, 1080), (bitmap.Width, bitmap.Height));
        using var source = await VideoSource.OpenAsync(video, mode: HardwareMode.Cpu, token: token);
        Assert.Equal((1920, 1080), (source.Width, source.Height));
        var opening = await source.GetFrameAsync(.4, token);
        var ending = await source.GetFrameAsync(1.5, token);
        Assert.False(opening.Bgra.AsSpan().SequenceEqual(ending.Bgra));
        File.Copy(image, Path.Combine(evidence, "ending.png"), true);
        File.Copy(video, Path.Combine(evidence, "titles.mp4"), true);
        Record("Quarter preview, full 1920 x 1080 PNG and 60-frame MP4 decoded. Opening and ending pixels differ.");
        var cancelled = Path.Combine(root, "cancelled.mp4");
        var jobId = await Start("export_video", cancelled);
        var answer = await Call("cancel_job", new { jobId, requestId = Guid.NewGuid() });
        Assert.True(answer.GetProperty("accepted").GetBoolean());
        await Job(jobId, "cancelled");
        Assert.False(File.Exists(cancelled));
        var rejected = await Job(await Start("render_frame", image), "failed");
        Assert.Equal("output_exists", rejected.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(existing, await File.ReadAllBytesAsync(image, token));
        Record("Cancellation left no partial MP4. Existing PNG was rejected and preserved.");
    }
}
