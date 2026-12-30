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
    [InlineData(0)]
    [InlineData(16.375)]
    public void ParallelImageInputKeepsAllPixelsAcrossStripBoundaries(double angle)
    {
        var size = new SKSizeI(1923, 1081);
        using var picture = new SKBitmap(91, 87);
        for (var y = 0; y < picture.Height; y++)
        {
            for (var x = 0; x < picture.Width; x++)
            {
                picture.SetPixel(x, y, new SKColor((byte)(x * 77), (byte)(y * 41), (byte)(x + y), (byte)(x * 3 + y)));
            }
        }
        picture.SetImmutable();
        using var source = SKImage.FromBitmap(picture);
        var layer = new ImageLayer(canvas => canvas.DrawImage(source, SKRect.Create(-7, -3, 1930, 1086),
            new SKSamplingOptions(SKFilterMode.Linear)));
        var draw = layer.Transform(new ClipTransform
        {
            Position = new(-1.713, 2.817), Scale = new(1.003, .992), Rotation = angle
        }, size);
        using var pool = new LayerSurfacePool(size);
        byte[] Read(Action<SKCanvas> action)
        {
            byte[] data = [];
            pool.WithInput(action, image =>
            {
                using var pixels = image!.PeekPixels();
                data = pixels.GetPixelSpan().ToArray();
            });
            return data;
        }
        var reference = Read(canvas => draw(canvas));
        Assert.True(reference.AsSpan().SequenceEqual(Read(draw)));
    }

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
        var path = await CreateVariableRateVideoAsync();
        var asset = FixtureMedia.Import(root.FullName, path);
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

        using var start = await pipeline.RecordPreviewAsync(new(0, file.Document.FrameRate), token, null);
        using var cut = await pipeline.RecordPreviewAsync(new(3, file.Document.FrameRate), token, null);
        using var back = await pipeline.RecordPreviewAsync(new(2, file.Document.FrameRate), token, new(2));
        Assert.True(Draw(canvas => canvas.DrawPicture(start)).Red > 220);
        Assert.True(Draw(canvas => canvas.DrawPicture(cut)).Blue > 220);
        Assert.True(Draw(canvas => canvas.DrawPicture(back)).Red > 220);

        foreach (var (index, hits, blue) in new[] { (0, 0, false), (3, 0, true), (2, 1, false), (3, 1, true) })
        {
            var profile = new PreviewRender();
            using var picture = await pipeline.RecordPreviewAsync(new(index, file.Document.FrameRate), token, profile,
                seek: token);
            var color = Draw(canvas => canvas.DrawPicture(picture));
            Assert.True(blue ? color.Blue > 220 : color.Red > 220);
            Assert.Equal(hits, profile.ScrubHits);
            Assert.Equal(0, profile.ProxyHits + profile.ProxyMisses);
        }

        // Capped prefetch must preserve pause, reverse seeks and export frames with source offsets, retiming and variable PTS.
        var trimmed = file with { Document = file.Document with { Range = new(.1, .9) } };
        using var limited = await FramePipeline.LoadAsync(trimmed, token, decodeMode: HardwareMode.Cpu);
        using var exact = await FramePipeline.LoadAsync(trimmed, token, decodeMode: HardwareMode.Cpu);
        foreach (var (index, next) in new[] { (0, 2), (2, 5), (5, 7), (1, 3), (0, 3), (3, 6) })
        {
            var frame = new FrameContext(index, file.Document.FrameRate);
            using var recorded = await limited.RecordPreviewAsync(frame, token, null, next);
            var expected = Draw(await exact.EvaluateAsync(frame, token));
            Assert.Equal(expected, Draw(canvas => canvas.DrawPicture(recorded)));
            Assert.Equal(expected, Draw(await limited.EvaluateAsync(frame, token)));
        }
        var recording = new PreviewRecording(nextSeconds: .2);
        recording.TrackVideo(source, .9);
        Assert.Equal(.9, recording.VideoTargets![source]);
        recording.TrackVideo(source, 1.2);
        Assert.Null(recording.VideoTargets[source]);
        for (var repeat = 0; repeat < 3; repeat++)
        {
            for (var index = 0; index < 10; index++)
            {
                using var later = await pipeline.RecordPreviewAsync(new(index, file.Document.FrameRate), token, null);
            }
        }
        pipeline.Dispose();
        Assert.True(Draw(canvas => canvas.DrawPicture(start)).Red > 220);
        Assert.True(Draw(canvas => canvas.DrawPicture(cut)).Blue > 220);
    }

    [Fact]
    public async Task OriginalScrubFramesRespectPresentationWindowsVersionsAndOutstandingReaders()
    {
        var path = await CreateVariableRateVideoAsync();
        var token = CancellationToken.None;
        using var source = await VideoSource.OpenAsync(path, token, 0, HardwareMode.Cpu);
        using var nextVersion = await VideoSource.OpenAsync(path, token, 0, HardwareMode.Cpu);
        var originals = new PreviewVideoFrames(128 * 64 * 4);
        using var held = new PreviewVideoLease();
        async Task<VideoFrame> ReadOriginalAsync(VideoSource input, double time, int hits)
        {
            var profile = new PreviewRender();
            var storage = await originals.AcquireOriginalAsync(input, time, profile, token);
            held.Hold(storage);
            Assert.Equal(hits, profile.ScrubHits);
            return storage.Frame;
        }
        var original = await ReadOriginalAsync(source, .3, 0);
        var bytes = original.Bgra.ToArray();
        Assert.Same(original, await ReadOriginalAsync(source, .89, 1));
        Assert.NotSame(original, await ReadOriginalAsync(source, .9, 0));
        await ReadOriginalAsync(source, .89, 0);
        await ReadOriginalAsync(nextVersion, .89, 0);
        originals.Clear();
        await ReadOriginalAsync(nextVersion, .89, 0);
        originals.Clear();
        Assert.Equal(bytes, original.Bgra);
    }

    private async Task<string> CreateVariableRateVideoAsync()
    {
        var path = Path.Combine(root.FullName, "vfr.mkv");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:size=128x64:duration=2:rate=10,drawbox=color=blue:t=fill:enable='gte(n,4)'",
            "-vf", "setpts=if(lt(N\\,4)\\,N\\,N+5)", "-fps_mode", "passthrough", "-c:v", "ffv1", path);
        return path;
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
