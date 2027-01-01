using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class CompositionTextureVersionTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-instance-textures-");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VideoTextureAdvancesInPreviewAndDecodedWorkerExport(bool inherited)
    {
        var path = Path.Combine(root.FullName, "texture.mkv");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:size=64x64:duration=1:rate=10,drawbox=color=blue:t=fill:enable='gte(n,5)'",
            "-c:v", "ffv1", path);
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, path);
        var photo = Image("still", SKColors.Green);
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Textures = new() { ["pattern"] = inherited ? video.Id : photo.Id }
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(material.Id) { Textures = inherited ? [] : new() { ["pattern"] = video.Id } }
        };
        var layer = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 1) { Shape = new(), Effects = [effect] };
        var main = Timeline("Show", layer);
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main], Sequence = main.Sequence,
            Scripts = [new(material.ShaderId, "Shader", "Pattern", """
                Texture2D<float4> pattern;
                float4 PSMain() : SV_Target { return pattern.Load(int3(16, 16, 0)); }
                """, []) { Path = "Assets/Pattern.hlsl" }],
            Assets = [video, photo],
            Resources = [new(material.Id, "Assets/Pattern.nvmat", JsonSerializer.Serialize(material))]
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        using (var pipeline = await FramePipeline.LoadAsync(file, token, true, decodeMode: HardwareMode.Cpu))
        {
            foreach (var frame in new[] { 3, 24 })
            {
                var draw = await pipeline.EvaluatePreviewAsync(new(frame, main.FrameRate), token, new(1));
                using var bitmap = new SKBitmap(64, 64);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                Check(bitmap.GetPixel(32, 32), frame == 3);
            }
        }
        var output = Path.Combine(root.FullName, "movie.mp4");
        await VideoExport.RunAsync(file, output, token, trusted: true);
        using var decoded = await VideoSource.OpenAsync(output, mode: HardwareMode.Cpu);
        foreach (var time in new[] { .1, .8 })
        {
            var frame = await decoded.GetFrameAsync(time);
            const int INDEX = (32 * 64 + 32) * 4;
            Check(new(frame.Bgra[INDEX + 2], frame.Bgra[INDEX + 1], frame.Bgra[INDEX]), time < .5);
        }

        static void Check(SKColor actual, bool red)
        {
            Assert.True(red ? actual.Red > 200 && actual.Blue < 50 : actual.Blue > 200 && actual.Red < 50,
                actual.ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FrozenTexturesFollowEveryNestedInstanceAndSkipReplacedAndRetiredInputs(bool inherited)
    {
        var red = Image("red", SKColors.Red);
        var blue = Image("blue", SKColors.Blue);
        var original = Image("original", SKColors.Lime);
        var retired = Image("retired", SKColors.Black);
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Textures = new() { ["pattern"] = original.Id }
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) };
        var layer = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 1) { Shape = new(), Effects = [effect] };
        var child = Timeline("Layer", layer);
        var nested = new Clip(Guid.NewGuid(), "Layer", ClipKind.Composition, 0, 1) { CompositionId = child.Id };
        var middle = Timeline("Card", nested);
        Clip Instance(int start, ProjectAsset? texture)
        {
            var instance = new Clip(Guid.NewGuid(), "Card", ClipKind.Composition, start, 1) { CompositionId = middle.Id };
            if (texture is null)
            {
                return instance;
            }
            var edit = new CompositionAddress(new(effect.Id, "pattern"), nested.Id);
            return CompositionProperties.Change(instance, edit, value => value with { AssetId = texture.Id });
        }
        var first = Instance(0, red);
        var second = Instance(1, blue);
        var removed = new CompositionAddress(new(effect.Id, "retired"), nested.Id);
        second = CompositionProperties.Change(second, removed, value => value with { AssetId = retired.Id });
        var main = inherited ? Timeline("Show", first, second, Instance(2, null)) : Timeline("Show", first, second);
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, middle, child], Sequence = main.Sequence,
            Scripts = [new(material.ShaderId, "Shader", "Pattern", """
                Texture2D<float4> pattern;
                float4 PSMain() : SV_Target { return pattern.Load(int3(0, 0, 0)); }
                """, []) { Path = "Assets/Pattern.hlsl" }],
            Assets = [red, blue, original, retired],
            Resources = [new(material.Id, "Assets/Pattern.nvmat", JsonSerializer.Serialize(material))]
        });
        File.Delete(FixtureMedia.Resolve(file, retired));
        if (!inherited)
        {
            File.Delete(FixtureMedia.Resolve(file, original));
        }
        Assert.True(ProjectReferences.UsesAsset(file.Document, retired.Id));
        await CheckPixels(file, inherited);
        using var frozen = await VersionExport.FreezeAsync(file, true);
        Assert.Equal(inherited ? 3 : 2, frozen.File.Document.Assets.Length);
        Assert.DoesNotContain(frozen.File.Document.Assets, asset => asset.Id == retired.Id);
        File.Delete(FixtureMedia.Resolve(file, red));
        File.Delete(FixtureMedia.Resolve(file, blue));
        File.Delete(FixtureMedia.Resolve(file, original));
        await CheckPixels(frozen.File, inherited);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => VersionExport.FreezeAsync(file, true));
        Assert.Contains(red.Name, error.Message);
    }

    [Fact]
    public async Task RewiredPassSkipsAStaleOverrideWhileTheImageOverrideStillSuppliesItsPixels()
    {
        var red = Image("source", SKColors.Red);
        var blue = Image("replacement", SKColors.Blue);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), first)
        {
            Passes = [new(first), new(second) { Inputs = new() { ["detail"] = 0 } }]
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) };
        var layer = new Clip(Guid.NewGuid(), "Image", ClipKind.Image, 0, 1) { AssetId = red.Id, Effects = [effect] };
        var child = Timeline("Image", layer);
        var original = new Clip(Guid.NewGuid(), "Original", ClipKind.Composition, 0, 1) { CompositionId = child.Id };
        var modified = original with
        {
            Id = Guid.NewGuid(), Name = "Modified", Start = 1,
            PropertyOverrides =
            [
                new(new(new(layer.Id, nameof(Clip.AssetId)))) { AssetId = blue.Id },
                new(new(new(effect.Id, "detail"))) { AssetId = Guid.NewGuid() }
            ]
        };
        var main = Timeline("Show", original, modified);
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, child], Sequence = main.Sequence,
            Scripts =
            [
                new(first, "Shader", "Source", """
                    Texture2D<float4> inputLayer;
                    float4 PSMain() : SV_Target { return inputLayer.Load(int3(32, 32, 0)); }
                    """, []) { Path = "Assets/Source.hlsl" },
                new(second, "Shader", "Second", """
                    Texture2D<float4> detail;
                    float4 PSMain() : SV_Target { return detail.Load(int3(32, 32, 0)); }
                    """, []) { Path = "Assets/Second.hlsl" }
            ],
            Assets = [red, blue],
            Resources = [new(material.Id, "Assets/Pattern.nvmat", JsonSerializer.Serialize(material))]
        });
        await CheckPixels(file, false);
        using var frozen = await VersionExport.FreezeAsync(file, true);
        File.Delete(FixtureMedia.Resolve(file, red));
        File.Delete(FixtureMedia.Resolve(file, blue));
        await CheckPixels(frozen.File, false);
    }

    private static async Task CheckPixels(ProjectFile file, bool inherited)
    {
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        async Task<SKColor> Color(long frame)
        {
            var draw = await pipeline.EvaluateAsync(new(frame, file.Document.FrameRate), default);
            using var bitmap = new SKBitmap(64, 64);
            using var canvas = new SKCanvas(bitmap);
            draw(canvas);
            return bitmap.GetPixel(32, 32);
        }
        Assert.Equal(SKColors.Red, await Color(0));
        Assert.Equal(SKColors.Blue, await Color(30));
        if (inherited)
        {
            Assert.Equal(SKColors.Lime, await Color(60));
        }
    }

    private static TimelineDocument Timeline(string name, params Clip[] clips) =>
        new(Guid.NewGuid(), name, $"Assets/{name}.nvtimeline", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = clips }] }
        };

    private ProjectAsset Image(string name, SKColor color)
    {
        var path = Path.Combine(root.FullName, name + ".png");
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return new(Guid.NewGuid(), AssetKind.Image, path);
    }

    public void Dispose() => root.Delete(true);
}
