using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MediaImportTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-media-import-");

    [Theory]
    [InlineData(0, PreviewPrecision.Full)]
    [InlineData(32, PreviewPrecision.Compact)]
    public async Task EditorTextureMatchesTheImportedBaseLevelWithoutPreparingPreviewLevels(int max, PreviewPrecision precision)
    {
        var path = Path.Combine(root.FullName, "texture.png");
        using var pixels = new SKBitmap(127, 65);
        pixels.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(pixels))
        using (var paint = new SKPaint { Color = new SKColor(35, 140, 128, 180), IsAntialias = true })
        {
            canvas.DrawCircle(60, 32, 30, paint);
        }
        using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, encoded.ToArray());
        var settings = new MediaImportSettings { MaxImageSize = max, Precision = precision, BleedTransparentEdges = true };
        using var texture = await ImportedImage.ReadTextureAsync(root.FullName, path, settings, default);
        var cache = Path.Combine(root.FullName, "Caches", "Imports");
        Assert.Empty(Directory.GetFiles(cache, "*.webp"));
        Assert.Equal(max == 0 ? 1 : 2, Directory.GetFiles(cache, "*.bgra").Length);
        using var full = await ImportedImage.OpenAsync(root.FullName, path, settings, default);
        Assert.True(full.HasMipmaps);
        using var actual = texture.PeekPixels();
        using var expected = full.Image.PeekPixels();
        Assert.Equal(expected.Info, actual.Info);
        Assert.True(actual.GetPixelSpan().SequenceEqual(expected.GetPixelSpan()));
    }

    [Fact]
    public async Task PixelCachePreservesOriginalBoundsRepairsDamageAndHonorsOverrides()
    {
        var path = Path.Combine(root.FullName, "alpha.png");
        using var pixels = new SKBitmap(128, 64);
        pixels.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(pixels))
        {
            using var paint = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(31, 12, 65, 44, paint);
        }
        using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, encoded.ToArray());
        var settings = new MediaImportSettings { MaxImageSize = 32, Precision = PreviewPrecision.Compact };
        var asset = FixtureMedia.Import(root.FullName, path) with { ImportSettings = settings };
        var file = new ProjectFile(Path.Combine(root.FullName, "Image.nvproj"), ProjectDocument.CreateDefault("image") with
        {
            Assets = [asset]
        });
        var original = AssetCatalog.Resolve(file, asset);
        await MediaImporter.PrepareAsync(root.FullName, asset, original, default);
        var directory = Path.Combine(root.FullName, "Caches", "Imports");
        Assert.NotEmpty(Directory.GetFiles(directory, "*.webp"));
        Assert.Equal(2, Directory.GetFiles(directory, "*.bgra").Length);
        Assert.Single(Directory.GetFiles(directory, "*.thumb"));
        var cache = Directory.GetFiles(directory, "*.bgra").MaxBy(p => new FileInfo(p).Length)!;
        using (var imported = await ImportedImage.OpenAsync(root.FullName, original, settings, default))
        {
            Assert.Equal(new SKSizeI(128, 64), imported.LogicalSize);
            Assert.Equal(new SKRect(31, 12, 96, 56), imported.AlphaBounds);
            Assert.Equal(32, imported.Image.Width);
            Assert.Equal(128, imported.Original.Width);
        }
        var good = await File.ReadAllBytesAsync(cache);
        await File.WriteAllBytesAsync(cache, new byte[good.Length]);
        await MediaImporter.PrepareAsync(root.FullName, asset, original, default);
        Assert.Equal(good, await File.ReadAllBytesAsync(cache));
        using var opaque = await ImportedImage.OpenAsync(root.FullName, original, settings with { Alpha = ImageAlpha.Opaque }, default);
        Assert.Equal(SKRect.Create(128, 64), opaque.AlphaBounds);
        Assert.Equal(encoded.ToArray(), await File.ReadAllBytesAsync(original));
    }

    [Fact]
    public async Task ImageOnlyPreviewUsesMipsWithoutLosingExportDetail()
    {
        var path = Path.Combine(root.FullName, "lines.png");
        using var pixels = new SKBitmap(32, 16);
        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                pixels.SetPixel(x, y, x % 2 == 0 ? SKColors.White : SKColors.Black);
            }
        }
        using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, encoded.ToArray());
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, path)
        {
            ImportSettings = new() { Precision = PreviewPrecision.Compact }
        };
        var clip = new Clip(Guid.NewGuid(), "Stripes", ClipKind.Image, 0, 1) { AssetId = asset.Id };
        var file = FixtureMedia.Create(root.FullName, new("Show", 32, 16, new(30))
        {
            Assets = [asset], Sequence = new() { Tracks = [new(Guid.NewGuid(), "Image", TrackKind.Standard) { Clips = [clip] }] }
        });
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        var frame = new NanoVideo.Core.Frames.FrameContext(0, file.Document.FrameRate);
        using var canvas = new SKCanvas(pixels);
        var interactive = await pipeline.EvaluatePreviewAsync(frame, default, new(2));
        interactive(canvas);
        Assert.InRange(pixels.GetPixel(16, 8).Red, (byte)120, (byte)136);
        var paused = await pipeline.EvaluatePreviewAsync(frame, default, null);
        paused(canvas);
        Assert.Equal(SKColors.White, pixels.GetPixel(16, 8));
        var export = await pipeline.EvaluateExportAsync(frame, false, default);
        export(canvas);
        Assert.Equal(SKColors.Black, pixels.GetPixel(17, 8));
    }

    [Fact]
    public async Task FrozenRenderSharesCacheButChoosesFrozenBytesAndSettings()
    {
        var path = Path.Combine(root.FullName, "card.png");
        using var pixels = new SKBitmap(32, 16);
        pixels.Erase(SKColors.Red.WithAlpha(85));
        using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(path, encoded.ToArray());
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, path)
        {
            ImportSettings = new() { Alpha = ImageAlpha.Opaque, Mipmaps = false }
        };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Image, 0, 1) { AssetId = image.Id };
        var file = FixtureMedia.Create(root.FullName, new("Show", 32, 16, new(30))
        {
            Assets = [image],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Visual", TrackKind.Standard) { Clips = [clip] }] }
        });
        var asset = Assert.Single(file.Document.Assets);
        var original = AssetCatalog.Resolve(file, asset);
        await MediaImporter.PrepareAsync(file.DirectoryPath, asset, original, default);
        using var frozen = await VersionExport.FreezeAsync(file, false);
        Assert.Equal(file.DirectoryPath, frozen.File.CacheProjectDirectory);
        pixels.Erase(SKColors.Blue);
        using var replacement = pixels.Encode(SKEncodedImageFormat.Png, 100);
        await File.WriteAllBytesAsync(original, replacement.ToArray());
        await MediaImporter.PrepareAsync(file.DirectoryPath, asset, original, default);
        using var pipeline = await FramePipeline.LoadAsync(frozen.File, default);
        var render = await pipeline.EvaluateAsync(new(0, file.Document.FrameRate), default);
        using var canvas = new SKCanvas(pixels);
        render(canvas);
        Assert.Equal(SKColors.Red, pixels.GetPixel(16, 8));
        Assert.False(Directory.Exists(Path.Combine(frozen.File.DirectoryPath, "Caches", "Imports")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(file.DirectoryPath, "Caches", "Imports"), "*.bgra").Length);
    }

    [Fact]
    public async Task VariableRateArchiveIsRandomAccessAndNeverReplacesExactFrames()
    {
        var path = Path.Combine(root.FullName, "vfr.mkv");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:size=128x64:duration=2:rate=10,drawbox=color=blue:t=fill:enable='gte(n,4)'",
            "-vf", "setpts=if(lt(N\\,4)\\,N\\,N+5)", "-fps_mode", "passthrough", "-c:v", "ffv1", path);
        var settings = new MediaImportSettings { VideoProxy = true, ProxySize = 16, ProxyQuality = 90 };
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, path) { ImportSettings = settings };
        await MediaImporter.PrepareAsync(root.FullName, asset, path, default);
        using var video = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
        var preview = new PreviewVideoFrames();
        preview.Attach(video, root.FullName, path, settings);
        var profile = new PreviewRender(2);
        var blue = await preview.ReadAsync(video, .9, profile, default);
        var red = await preview.ReadAsync(video, .88, profile, default);
        Assert.Equal(.3, red.Seconds, 6);
        Assert.Equal(16, red.Height);
        Assert.True(blue.Bgra[0] > 220 && red.Bgra[2] > 220);
        Assert.Equal(2, profile.ProxyHits);
        Assert.Null(video.Backend);
        Assert.Equal(64, (await video.GetFrameAsync(.88)).Height);
        preview.Clear();
    }

    [Fact]
    public async Task FilteredScoreRoundTripsMetersChannelsMarkersAndStableTrackKeys()
    {
        var path = Path.Combine(root.FullName, "event.nvasset");
        var source = new EventScoreAsset
        {
            DurationSeconds = 5, TrackNames = ["One", "Two"], Channels = [1, 2, 5],
            Notes = [new(0, 1, 0, 66, .125f), new(1, 2, 1, 70, .5f), new(2, 3, 1, 77, 1)],
            Tempos = [new(0, 500000), new(480, 1000000)],
            Meters = [new(0, 4, 4), new(1920, 3, 8)], Markers = [new(1, "Intro", 0)]
        };
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(DataAssetDocument.From(source, EventScoreAsset.TYPE_ID)));
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, path)
        {
            ImportSettings = new() { MidiTrack = 1, MidiChannel = 2, Transpose = 4, VelocityScale = 1.5 }
        };
        var expected = EventScore.FromAsset(source);
        var result = await MediaImporter.ReadScoreAsync(root.FullName, asset, path, default);
        var score = EventScore.FromAsset(result);
        Assert.Equal([2], result.Channels);
        Assert.Equal(new NanoVideo.Core.Frames.NoteEvent(1, 2, 1, 74, .75f), Assert.Single(result.Notes));
        Assert.Equal(expected.TrackKeys, result.TrackKeys);
        Assert.Equal(new MidiPosition(2, 2, 60, 3, 8), score.PositionAt(4));
        Assert.Equal(source.Markers, score.Markers);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(DataAssetDocument.From(result, EventScoreAsset.TYPE_ID)));
        var child = asset with { Origin = new(asset.Id, "score", "Score") };
        var materialized = await MediaImporter.ReadScoreAsync(root.FullName, child, path, default);
        Assert.Equal(result.Notes, materialized.Notes);
        Assert.Equal(result.TrackKeys, materialized.TrackKeys);
    }

    public void Dispose() => root.Delete(true);
}
