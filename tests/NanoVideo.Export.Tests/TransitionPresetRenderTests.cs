using NanoVideo.Pipeline;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Media;

namespace NanoVideo.Export.Tests;

public sealed class TransitionPresetRenderTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("vm-transitions-");

    public static TheoryData<int> Presets => new(Enumerable.Range(1, 30));

    [Fact]
    public async Task ReusedVideoOverlapsItsActualTailAndHeadWithItsOwnSound()
    {
        var source = Path.Combine(directory.FullName, "two-colors.mkv");
        await ExportTools.RunAsync("ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i",
            "color=red:size=64x36:duration=1:rate=24,drawbox=color=blue:t=fill:enable='gte(t,0.5)'",
            "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=1", "-c:v", "ffv1", "-c:a", "pcm_s16le", source);
        var asset = FixtureMedia.Import(directory.FullName, source);
        var a = new Clip(Guid.NewGuid(), "前", ClipKind.Video, 0, 1) { AssetId = asset.Id, SourceDuration = 1 };
        var b = a with { Id = Guid.NewGuid(), Name = "后", Start = .5 };
        var track = new Track(Guid.NewGuid(), "视频", TrackKind.Standard)
        {
            Clips = [a, b],
            Transitions = [new(Guid.NewGuid(), a.Id, b.Id, .5, new(Guid.NewGuid(), TransitionPresets.All[0].Id))]
        };
        var document = new ProjectDocument("视频", 64, 36, new(24))
        {
            Assets = [asset], Sequence = new() { Tracks = [track] }
        };
        var file = new ProjectFile(Path.Combine(directory.FullName, "video.nvproj"), document);
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        Assert.Equal(1.5, pipeline.Duration.TotalSeconds);
        Assert.True(pipeline.Mix.HasAudio);
        Assert.True((await Render(pipeline, 24))[32].Blue > 240);
        var mix = (await Render(pipeline, 18))[32];
        Assert.InRange(mix.Red, (byte)120, (byte)135);
        Assert.InRange(mix.Blue, (byte)120, (byte)135);
        Assert.True((await Render(pipeline, 6))[32].Red > 240);
        Assert.Equal(mix, (await Render(pipeline, 18))[32]);
        var path = Path.Combine(directory.FullName, "out.mp4");
        await VideoExport.RunAsync(file, path, default);
        using var rendered = await VideoSource.OpenAsync(path);
        Assert.True(rendered.HasAudio);
        Assert.Equal(1.5, rendered.DurationSeconds.TotalSeconds);
        var frame = await rendered.GetFrameAsync(.75);
        Assert.InRange(frame.Bgra[0], (byte)108, (byte)149);
        Assert.InRange(frame.Bgra[2], (byte)108, (byte)149);
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public async Task SamplesTheCutAndItsAlphaInBothDirections(int preset)
    {
        var graph = TransitionPresets.All[preset - 1];
        var red = Image("A", 137, 53, SKColors.Red, SKColors.Yellow);
        var green = Image("B", 49, 91, SKColors.Lime);
        var clear = Image("clear", 48, 30, SKColors.Transparent);
        var half = Image("half", 48, 30, SKColors.Red.WithAlpha(128));
        var blue = Image("background", 72, 72, SKColors.Blue);
        var a = Still(red, 0, 2);
        var b = Still(green, 1, 2);
        var x = Still(clear, 3, 2);
        var y = Still(clear, 4, 2);
        var left = Still(half, 6, 2);
        var right = Still(half, 7, 2);
        var foreground = new Track(Guid.NewGuid(), "转场", TrackKind.Standard)
        {
            Clips = [a, b, x, y, left, right],
            Transitions =
            [
                new(Guid.NewGuid(), a.Id, b.Id, 1, new(Guid.NewGuid(), graph.Id)),
                new(Guid.NewGuid(), x.Id, y.Id, 1, new(Guid.NewGuid(), graph.Id)),
                new(Guid.NewGuid(), left.Id, right.Id, 1, new(Guid.NewGuid(), graph.Id))
            ]
        };
        var background = new Track(Guid.NewGuid(), "底色", TrackKind.Standard) { Clips = [Still(blue, 0, 9)] };
        foreach (var (width, height) in new[] { (96, 54), (54, 96) })
        {
            var document = new ProjectDocument(graph.Name, width, height, new(24))
            {
                Assets = [red, green, clear, half, blue], Sequence = new() { Tracks = [foreground, background] }
            };
            var file = new ProjectFile(Path.Combine(directory.FullName, "test.nvproj"), document);
            using var pipeline = await FramePipeline.LoadAsync(file, default);
            var start = await Render(pipeline, 24);
            var middle = await Render(pipeline, 36);
            var end = await Render(pipeline, 48);
            Assert.Equal(SKColors.Red, start[width * (height / 2) + width / 4]);
            Assert.Equal(SKColors.Yellow, start[width * (height / 2) + width * 3 / 4]);
            Assert.Equal(SKColors.Lime, end[end.Length / 2 + width / 2]);
            Assert.False(start.AsSpan().SequenceEqual(middle));
            Assert.False(end.AsSpan().SequenceEqual(middle));
            Assert.Equal(end, await Render(pipeline, 49));
            Assert.Equal(middle, await Render(pipeline, 36));
            Assert.Equal(start, await Render(pipeline, 24));
            Assert.Equal(start, await Render(pipeline, 23));
            var translucent = await Render(pipeline, 180);
            Assert.True(Array.TrueForAll(translucent, pixel => pixel.Blue >= 126 && pixel.Red <= 129),
                $"「{graph.Name}」丢失了上方图层的半透明度。");
            foreach (var index in new[] { 120, 108, 102, 96 })
            {
                var underlay = await Render(pipeline, index);
                Assert.True(Array.TrueForAll(underlay, pixel => pixel == SKColors.Blue),
                    $"「{graph.Name}」在第 {index} 帧遮挡了下方蓝色图层。");
            }
        }
    }

    private ProjectAsset Image(string name, int width, int height, SKColor color, SKColor? right = null)
    {
        var path = Path.Combine(directory.FullName, name + ".png");
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        if (right is { } second)
        {
            bitmap.Erase(second, new SKRectI(width / 2, 0, width, height));
        }
        using (var output = File.Create(path))
        {
            Assert.True(bitmap.Encode(output, SKEncodedImageFormat.Png, 100));
        }
        return FixtureMedia.Import(directory.FullName, path);
    }

    private static Clip Still(ProjectAsset asset, double start, double duration) =>
        new(Guid.NewGuid(), asset.Name, ClipKind.Image, start, duration) { AssetId = asset.Id };

    private static async Task<SKColor[]> Render(FramePipeline pipeline, long index)
    {
        var draw = await pipeline.EvaluateAsync(new(index, new(24)), default);
        using var bitmap = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.Pixels;
    }

    public void Dispose()
    {
        directory.Delete(true);
    }
}
