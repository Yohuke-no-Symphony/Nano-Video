using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class PreviewQualityTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-preview-quality-");

    [Theory]
    [InlineData(1, 2, 2, 128)]
    [InlineData(1, 4, 4, 64)]
    [InlineData(2, 4, 1, 253)]
    public async Task ShaderReadsItsRealResolutionAndLogicalTimeWhileExportKeepsTheOriginal(
        int passes, int requested, int actual, int red)
    {
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader)
        {
            Passes = Enumerable.Range(0, passes).Select(_ => new MaterialPass(shader)).ToArray()
        };
        var clip = new Clip(Guid.NewGuid(), "Blue", ClipKind.Shape, 0, 1)
        {
            Shape = new() { Fill = 0xFF0000FF },
            Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }]
        };
        var file = Create(Document(clip) with
        {
            Scripts = [new(shader, "Shader", "Size", """
                    float2 resolution;
                    float time;
                    Texture2D<float4> inputLayer;
                    float4 PSMain(float4 pos : SV_Position) : SV_Target
                    {
                        float blue = inputLayer.Load(int3(pos.xy, 0)).b;
                        return float4(resolution.x / 128, time, blue, 1);
                    }
                    """, []) { Path = "Assets/Size.hlsl" }],
            Resources = [new(material.Id, "Assets/Size.nvmat", JsonSerializer.Serialize(material))]
        });
        var token = CancellationToken.None;
        using var pipeline = await FramePipeline.LoadAsync(file, token, true);
        Assert.Equal(passes == 1, pipeline.CanScalePreview);
        Assert.Equal(new SKSizeI(127, 63), pipeline.Size);
        var context = new FrameContext(5, file.Document.FrameRate);
        var request = new PreviewRender(requested);
        var preview = await pipeline.EvaluatePreviewAsync(context, token, request);
        var export = await pipeline.EvaluateAsync(context, token);
        Assert.Equal(actual, request.Divisor);
        var color = Draw(preview);
        Assert.InRange((int)color.Red, red - 1, red + 1);
        Assert.InRange((int)color.Green, 126, 129);
        Assert.Equal(255, color.Blue);
        var original = Draw(export);
        Assert.InRange((int)original.Red, 252, 254);
        Assert.Equal(color.Green, original.Green);
        Assert.Equal(color.Blue, original.Blue);
        Assert.Equal(color, Draw(preview));
    }

    [Fact]
    public async Task VariableRateProxyUsesSourceTimeAfterTrimmingAndRetimingAndKeepsFullFramesSeparate()
    {
        var path = Path.Combine(root.FullName, "vfr.mkv");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:size=128x64:duration=2:rate=10,drawbox=color=blue:t=fill:enable='gte(n,4)'",
            "-vf", "setpts=if(lt(N\\,4)\\,N\\,N+5)", "-fps_mode", "passthrough", "-c:v", "ffv1", path);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, path, true);
        var clip = new Clip(Guid.NewGuid(), "Cut", ClipKind.Video, 0, 1)
        {
            AssetId = asset.Id, SourceIn = .3, Speed = 2, IncludeAudio = false
        };
        var file = Create(Document(clip) with { Assets = [asset] });
        var token = CancellationToken.None;
        using var pipeline = await FramePipeline.LoadAsync(file, token, decodeMode: HardwareMode.Cpu);
        Assert.True(pipeline.CanScalePreview);
        foreach (var (frame, divisor, hit, blue) in new[]
                 {
                     (0, 2, 0, false), (2, 2, 1, false), (3, 2, 0, true), (2, 2, 1, false),
                     (1, 4, 0, false), (2, 4, 1, false), (3, 1, 0, true)
                 })
        {
            var profile = new PreviewRender(divisor);
            var context = new FrameContext(frame, file.Document.FrameRate);
            var pixel = Draw(await pipeline.EvaluatePreviewAsync(context, token, profile));
            Assert.Equal(hit, profile.ProxyHits);
            Assert.Equal(divisor == 1 ? 0 : 1 - hit, profile.ProxyMisses);
            Assert.True(blue ? pixel.Blue > 220 : pixel.Red > 220);
            Assert.Equal(pixel, Draw(await pipeline.EvaluateAsync(context, token)));
        }

        var proxies = new PreviewVideoFrames();
        var sample = new PreviewRender(2);
        using var source = await VideoSource.OpenAsync(path, token, mode: HardwareMode.Cpu);
        var proxy = await proxies.ReadAsync(source, .3, sample, token);
        Assert.Equal(64, proxy.Width);
        Assert.Equal(32, proxy.Height);
        Assert.Equal(.3, proxy.Seconds, 6);
        Assert.Same(proxy, await proxies.ReadAsync(source, .89, sample, token));
        Assert.Equal(128, (await source.GetFrameAsync(.89, token)).Width);
        using var nextVersion = await VideoSource.OpenAsync(path, token, mode: HardwareMode.Cpu);
        Assert.NotSame(proxy, await proxies.ReadAsync(nextVersion, .89, sample, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => proxies.ReadAsync(source, .4, sample, new(true)));
        proxies.Clear();
        Assert.NotSame(proxy, await proxies.ReadAsync(source, .4, sample, token));
    }

    private ProjectFile Create(ProjectDocument document) => new(Path.Combine(root.FullName, "Preview.nvproj"), document);

    private static ProjectDocument Document(Clip clip) => new("Preview", 127, 63, new(10))
    {
        Sequence = new() { Tracks = [new(Guid.NewGuid(), "Picture", TrackKind.Standard) { Clips = [clip] }] }
    };

    private static SKColor Draw(Action<SKCanvas> draw)
    {
        using var buffer = new SKBitmap(127, 63);
        using var canvas = new SKCanvas(buffer);
        draw(canvas);
        return buffer.GetPixel(109, 51);
    }

    public void Dispose() => root.Delete(true);
}
