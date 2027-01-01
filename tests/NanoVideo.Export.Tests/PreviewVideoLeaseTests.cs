using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class PreviewVideoLeaseTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-video-lease-");

    private async Task<string> VideoAsync()
    {
        var path = Path.Combine(root.FullName, "cut.mkv");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:size=64x64:rate=20:duration=2,drawbox=color=blue:t=fill:enable='gte(n,5)'",
            "-c:v", "ffv1", path);
        return path;
    }

    [Fact]
    public async Task EachWarmupStepReturnsNestedBuffersWithoutInvalidatingAnEarlierPicture()
    {
        using var source = await VideoSource.OpenAsync(await VideoAsync(), cacheBytes: 1, mode: HardwareMode.Cpu);
        using var retained = await RecordAsync();
        var first = Draw(canvas => canvas.DrawPicture(retained));
        Assert.True(first.Red > 220);

        var buffers = new HashSet<byte[]>();
        for (var index = 1; index < 30; index++)
        {
            using var step = new PreviewVideoLease();
            var nested = new PreviewRecording(isWarmup: true, videoLease: step).ForChild();
            Assert.True(nested.IsWarmup);
            Assert.Same(step, nested.VideoLease);
            var frame = await source.AcquireFrameAsync(index / 20d, default);
            nested.VideoLease!.Hold(frame);
            buffers.Add(frame.Frame.Bgra);
            Assert.Equal(index / 20d, frame.Seconds, 9);
            Assert.True(frame.Frame.Bgra[index < 5 ? 2 : 0] > 220);
        }
        // Cache two consecutive frames and a reusable read buffer. The number of arrays must be independent of warmup length.
        Assert.InRange(buffers.Count, 3, 4);
        source.Dispose();
        Assert.Equal(first, Draw(canvas => canvas.DrawPicture(retained)));

        async Task<SKPicture> RecordAsync()
        {
            using var lease = new PreviewVideoLease();
            await using var work = new PreviewWork(new(64, 64), default);
            var child = new PreviewRecording(work, nextSeconds: .2, videoLease: lease).ForChild().ForChild();
            Assert.Same(lease, child.VideoLease);
            Assert.Null(child.Work);
            Assert.Null(child.NextSeconds);
            var frame = await source.AcquireFrameAsync(0, default);
            child.VideoLease!.Hold(frame);
            using var recorder = new SKPictureRecorder();
            var draw = work.Record(new VideoLayer(frame).Draw);
            draw(recorder.BeginRecording(SKRect.Create(64, 64)));
            return recorder.EndRecording();
        }
    }

    [Fact]
    public async Task NestedVideoKeepsRecordedAndDelayedFramesAcrossSparsePlaybackAndBackwardSeek()
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, await VideoAsync());
        var child = Timeline("Footage", new(Guid.NewGuid(), "Cut", ClipKind.Video, 0, 2)
        {
            AssetId = asset.Id, IncludeAudio = false
        });
        var middle = Timeline("Card", new(Guid.NewGuid(), "Inner", ClipKind.Composition, 0, 2) { CompositionId = child.Id });
        var main = Timeline("Show", new(Guid.NewGuid(), "Outer", ClipKind.Composition, 0, 2) { CompositionId = middle.Id });
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Sequence = main.Sequence,
            Timelines = [main, middle, child], Assets = [asset]
        });
        using var pipeline = await FramePipeline.LoadAsync(file, default, decodeMode: HardwareMode.Cpu);
        using var output = await FramePipeline.LoadAsync(file, default, decodeMode: HardwareMode.Cpu);
        Assert.False(output.SupportsRecordedExport);
        using var direct = new SKBitmap(64, 64);
        using var deferred = new SKBitmap(64, 64);
        using var target = new SKCanvas(direct);
        using var baseline = new SKCanvas(deferred);
        foreach (var index in new[] { 1, 4, 5, 6, 20, 3, 4, 5 })
        {
            target.Clear(SKColors.Transparent);
            baseline.Clear(SKColors.Transparent);
            var draw = await pipeline.EvaluateExportAsync(new(index, main.FrameRate), true, default);
            draw(baseline);
            await output.DrawExportAsync(new(index, main.FrameRate), true, target, default);
            Assert.Equal(deferred.Bytes, direct.Bytes);
        }
        var paused = await pipeline.EvaluateAsync(new(1, main.FrameRate), default);
        using var first = await pipeline.RecordPreviewAsync(new(3, main.FrameRate), default, null, 7);
        var red = Draw(canvas => canvas.DrawPicture(first));
        Assert.True(red.Red > 220);
        foreach (var index in new[] { 7, 11, 15, 4, 8, 12, 16, 20, 24, 28 })
        {
            using var next = await pipeline.RecordPreviewAsync(new(index, main.FrameRate), default, null, index + 4);
            var pixel = Draw(canvas => canvas.DrawPicture(next));
            Assert.True(index < 5 ? pixel.Red > 220 : pixel.Blue > 220);
        }
        Assert.Equal(red, Draw(paused));
        pipeline.Dispose();
        Assert.Equal(red, Draw(canvas => canvas.DrawPicture(first)));

        static TimelineDocument Timeline(string name, Clip clip) =>
            new(Guid.NewGuid(), name, $"Assets/{name}.nvtimeline", 64, 64, new(20))
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
            };
    }

    private static SKColor Draw(Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.GetPixel(32, 32);
    }

    public void Dispose() => root.Delete(true);
}
