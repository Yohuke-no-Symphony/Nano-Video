using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class InterludeCutTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-interlude-");

    [Fact]
    public async Task SixSecondSilentInterludeCutsOnBothFrameAndStereoSampleBoundaries()
    {
        var source = Path.Combine(directory.FullName, "program.mkv");
        await ExportTools.RunAsync("ffmpeg", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i",
            "color=red:size=64x36:duration=2:rate=60,drawbox=color=blue:t=fill:enable='gte(t,1)'",
            "-f", "lavfi", "-i", "aevalsrc='if(lt(t,1),0.25,-0.25)|if(lt(t,1),-0.125,0.125)':d=2:s=48000",
            "-c:v", "ffv1", "-c:a", "pcm_s16le", source);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, source, true);
        var first = new Clip(Guid.NewGuid(), "上半场", ClipKind.Video, 0, 1) { AssetId = asset.Id };
        var interlude = new Clip(Guid.NewGuid(), "过场", ClipKind.Shape, 1, 6)
        {
            Shape = new() { Fill = 0xFF00FF00 }
        };
        var last = first with { Id = Guid.NewGuid(), Name = "下半场", Start = 7, SourceIn = 1 };
        var row = new Track(Guid.NewGuid(), "节目", TrackKind.Standard) { Clips = [first, interlude, last] };
        var document = new ProjectDocument("切点", 1920, 1080, new(60))
        {
            Assets = [asset], Sequence = new() { Tracks = [row] }
        };
        using var pipeline = await FramePipeline.LoadAsync(new(Path.Combine(directory.FullName, "test.nvproj"), document), default);
        using var pixels = new SKBitmap(document.Width, document.Height);
        using var canvas = new SKCanvas(pixels);
        async Task<SKColor> ColorAt(int index)
        {
            var draw = await pipeline.EvaluateAsync(new(index, document.FrameRate), default);
            draw(canvas);
            return pixels.GetPixel(document.Width / 2, document.Height / 2);
        }
        Assert.Equal(8, pipeline.Duration);
        Assert.True((await ColorAt(59)).Red > 240);
        Assert.Equal(SKColors.Lime, await ColorAt(60));
        Assert.Equal(SKColors.Lime, await ColorAt(419));
        Assert.True((await ColorAt(420)).Blue > 240);
        var stereo = new float[4];
        pipeline.Mix.Read(AudioMix.SAMPLE_RATE - 1, stereo);
        Assert.Equal([.25f, -.125f, 0, 0], stereo);
        pipeline.Mix.Read(AudioMix.SAMPLE_RATE * 7 - 1, stereo);
        Assert.Equal([0, 0, -.25f, .125f], stereo);
    }

    public void Dispose() => directory.Delete(true);
}
