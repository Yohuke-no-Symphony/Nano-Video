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

    [Fact]
    public async Task RecordedImageInputsReuseOnlyMatchingPixelsAndStillEvaluateTheShader()
    {
        var path = Path.Combine(root.FullName, "red.png");
        using var pixels = new SKBitmap(256, 128);
        pixels.Erase(SKColors.Red);
        using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, encoded.ToArray());
        var asset = FixtureMedia.Import(root.FullName, path);
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader);
        var clip = new Clip(Guid.NewGuid(), "Image", ClipKind.Image, 0, 1)
        {
            AssetId = asset.Id,
            Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }]
        };
        var file = Create(Document(clip) with
        {
            Assets = [asset],
            Scripts = [new(shader, "Shader", "Clock", """
                    float time;
                    Texture2D<float4> inputLayer;
                    float4 PSMain(float4 pos : SV_Position) : SV_Target
                    {
                        return float4(inputLayer.Load(int3(pos.xy, 0)).r, time, 0, 1);
                    }
                    """, []) { Path = "Assets/Clock.hlsl" }],
            Resources = [new(material.Id, "Assets/Clock.nvmat", JsonSerializer.Serialize(material))]
        });
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        async Task CheckAsync(int index, int divisor, bool exact, int hits, int red)
        {
            var profile = new PreviewRender(divisor) { Exact = exact };
            using var picture = await pipeline.RecordPreviewAsync(new(index, new(10)), default, profile);
            var pixel = Draw(canvas => canvas.DrawPicture(picture));
            Assert.Equal(red, pixel.Red);
            Assert.InRange(Math.Abs(pixel.Green - index * 25.5), 0, 1);
            Assert.Equal(hits, profile.ImageInputHits);
            var size = profile.RasterSize(pipeline.Size);
            var bytes = size.Width * size.Height * 4;
            Assert.Equal(hits * bytes, profile.Transfers.ReusedBytes);
            Assert.Equal((1 - hits) * bytes, profile.Transfers.UploadedBytes);
            Assert.Equal(bytes, profile.Transfers.ReadbackBytes);
        }
        await CheckAsync(0, 1, false, 0, 255);
        await CheckAsync(1, 1, false, 1, 255);
        await CheckAsync(2, 4, false, 0, 255);
        await CheckAsync(3, 4, false, 1, 255);
        await CheckAsync(4, 4, true, 0, 255);
        await CheckAsync(5, 4, true, 1, 255);
        var sequence = file.Document.Sequence;
        var moved = clip with { Transform = new() { Position = new(-90, 0) } };
        var update = file.Document with
        {
            Sequence = sequence with { Tracks = [sequence.Tracks[0] with { Clips = [moved] }] }
        };
        Assert.True(pipeline.TryUpdateVisuals(update));
        await CheckAsync(6, 4, true, 0, 0);
        await CheckAsync(7, 4, true, 1, 0);
    }

    [Fact]
    public async Task MaterialRasterAndRecordedImageSelectTheSameMipAtQuarterScale()
    {
        var path = Path.Combine(root.FullName, "mips.png");
        using var pixels = new SKBitmap(256, 128);
        for (var y = 0; y < pixels.Height; ++y)
        {
            for (var x = 0; x < pixels.Width; ++x)
            {
                pixels.SetPixel(x, y, x % 8 < 4 ? SKColors.Red : SKColors.Blue);
            }
        }
        using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, encoded.ToArray());
        using var image = await ImportedImage.OpenAsync(root.FullName, path, new(), default);
        var bounds = SKRect.Create(256, 128);
        using var recorder = new SKPictureRecorder();
        image.Draw(recorder.BeginRecording(bounds), bounds, 4, false);
        using var recorded = recorder.EndRecording();
        using var pool = new LayerSurfacePool(new(256, 128));
        byte[] Raster(Action<SKCanvas> draw)
        {
            byte[] bytes = [];
            pool.WithInput(draw, result =>
            {
                using var data = result!.PeekPixels();
                bytes = data.GetPixelSpan().ToArray();
            }, new(64, 32));
            return bytes;
        }
        var reference = Raster(canvas => image.Draw(canvas, bounds, 1, false));
        Assert.NotEqual(reference[0], reference[4]);
        Assert.Equal(reference, Raster(canvas => image.Draw(canvas, bounds, 4, false)));
        Assert.Equal(reference, Raster(canvas => canvas.DrawPicture(recorded)));
    }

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

        var regular = new PreviewRender();
        using var start = await pipeline.RecordPreviewAsync(new(0, file.Document.FrameRate), token, regular);
        Assert.Null(regular.PrefetchReadyOnDemand);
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
            Assert.NotNull(profile.PrefetchReadyOnDemand);
            Assert.Single(profile.VideoReads(0)!);
        }
        var reduced = new PreviewRender(2);
        using var scaled = await pipeline.RecordPreviewAsync(new(2, file.Document.FrameRate), token, reduced, seek: token);
        Assert.Null(reduced.PrefetchReadyOnDemand);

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

    [Fact]
    public async Task ImmediateMaterialInputPreservesPremultipliedVideoAndTransparentEdges()
    {
        var path = Path.Combine(root.FullName, "source.mov");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=0x6B9ED3@0.5:size=256x128:duration=0.2,format=yuva444p10le",
            "-c:v", "prores_ks", "-profile:v", "4", "-alpha_bits", "16", path);
        var asset = FixtureMedia.Import(root.FullName, path);
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader);
        var clip = new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, .2)
        {
            AssetId = asset.Id, IncludeAudio = false,
            Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }]
        };
        var file = Create(Document(clip) with
        {
            Width = 256, Height = 128, Assets = [asset],
            Scripts = [new(shader, "Shader", "Copy", """
                Texture2D<float4> inputLayer;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    return inputLayer.Load(int3(pos.xy, 0));
                }
                """, []) { Path = "Assets/Copy.hlsl" }],
            Resources = [new(material.Id, "Assets/Copy.nvmat", JsonSerializer.Serialize(material))]
        });
        using var pipeline = await FramePipeline.LoadAsync(file, default, true, decodeMode: HardwareMode.Cpu);
        using var reference = await FramePipeline.LoadAsync(file, default, true, decodeMode: HardwareMode.Cpu);
        var info = new SKImageInfo(256, 128, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var expected = new SKBitmap(info);
        using var actual = new SKBitmap(info);
        using var target = new SKCanvas(actual);
        using var baseline = new SKCanvas(expected);
        for (var i = 0; i < 2; i++)
        {
            var context = new FrameContext(i, file.Document.FrameRate);
            target.Clear(SKColors.Transparent);
            baseline.Clear(SKColors.Transparent);
            var deferred = await reference.EvaluateExportAsync(context, true, default);
            deferred(baseline);
            await pipeline.DrawExportAsync(context, true, target, default);
            Assert.InRange(expected.GetPixel(0, 0).Alpha, (byte)125, (byte)130);
            Assert.Equal(expected.Bytes, actual.Bytes);
        }
    }

    [Fact]
    public async Task ScrubIntervalTimingDistinguishesPreviouslyCachedAndNewlyPreparedFrames()
    {
        var path = await CreateVariableRateVideoAsync();
        using var source = await VideoSource.OpenAsync(path, default, 0, HardwareMode.Cpu);
        var originals = new PreviewVideoFrames(128 * 64 * 4);
        using var held = new PreviewVideoLease();
        try
        {
            var profile = new PreviewRender();
            var input = System.Diagnostics.Stopwatch.GetTimestamp();
            var prepared = await originals.AcquireOriginalAsync(source, .3, profile, default, prefetch: true);
            held.Hold(prepared);
            Assert.Equal(0, profile.ScrubHits);
            var subsequentInput = System.Diagnostics.Stopwatch.GetTimestamp();
            var same = await originals.AcquireOriginalAsync(source, .89, profile, default);
            held.Hold(same);
            Assert.Same(prepared, same);
            Assert.Equal(1, profile.ScrubHits);
            var first = JsonSerializer.SerializeToElement(profile.VideoReads(input));
            Assert.True(first[0].GetProperty("Prefetch").GetBoolean());
            Assert.Equal("interval", first[1].GetProperty("Path").GetString());
            Assert.False(first[1].GetProperty("intervalBeforeInput").GetBoolean());
            var repeat = JsonSerializer.SerializeToElement(profile.VideoReads(subsequentInput));
            Assert.True(repeat[1].GetProperty("intervalBeforeInput").GetBoolean());
        }
        finally
        {
            originals.Clear();
        }
    }

    [Fact]
    public async Task CanceledScrubDoesNotConsumeCachedPixelsOrInvalidateTheNextOriginal()
    {
        var path = await CreateVariableRateVideoAsync();
        using var source = await VideoSource.OpenAsync(path, default, 0, HardwareMode.Cpu);
        var originals = new PreviewVideoFrames(1024 * 1024, cacheNeighbors: true);
        using var held = new PreviewVideoLease();
        try
        {
            var stored = await originals.AcquireOriginalAsync(source, .3, null, default);
            held.Hold(stored);
            using var stop = new CancellationTokenSource();
            stop.Cancel();
            var profile = new PreviewRender();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                originals.AcquireOriginalAsync(source, .89, profile, default, stop.Token));
            Assert.Equal(0, profile.ScrubHits);
            var next = await originals.AcquireOriginalAsync(source, .9, profile, default);
            held.Hold(next);
            Assert.NotSame(stored, next);
            var previous = await originals.AcquireOriginalAsync(source, .89, profile, default);
            held.Hold(previous);
            Assert.Same(stored, previous);
            Assert.Equal(1, profile.ScrubHits);
            Assert.InRange(originals.NeighborBytes, 0, 256 * 1024);
        }
        finally
        {
            originals.Clear();
        }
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
