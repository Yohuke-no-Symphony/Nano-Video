using NanoVideo.Pipeline;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media.Tests;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class BindingPipelineTests : IDisposable
{
    private readonly AudioFixture fixture = new();

    [Fact]
    public async Task OverlappingMutedClipSourcesCancelBeforeEnergyAnalysisAndAssetsIgnoreCuts()
    {
        var asset = FixtureMedia.Import(fixture.DirectoryPath, fixture.Path);
        var left = new Clip(Guid.NewGuid(), "前段", ClipKind.Audio, .25, .5) { AssetId = asset.Id, Muted = true };
        var right = left with { Id = Guid.NewGuid(), Start = .5, SourceIn = .258 };
        var top = Row(left);
        var source = NodeCatalog.Create("Audio", 0, 0);
        var energy = NodeCatalog.Create("Energy", 0, 0);
        var shader = NodeCatalog.Create("Shader", 0, 0) with
        {
            Source = "float motion; float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return float4(motion,0,0,1); }"
        };
        var output = Subgraphs.Port(false, "结果", "Layer", 0, 0);
        var graph = new NodeGraph([source, energy, shader, output],
        [
            new(source.Id, "audio", energy.Id, "audio"), new(energy.Id, "energy", shader.Id, "motion"),
            new(shader.Id, "layer", output.Id, "value")
        ]);
        async Task<byte> Red(int frame, params Guid[] inputs)
        {
            using var pipeline = await Load(graph, source, inputs, [asset], top, Row(right));
            Assert.False(pipeline.Mix.HasAudio);
            using var pixels = await Render(pipeline, frame);
            return pixels.GetPixel(0, 0).Red;
        }
        Assert.InRange(await Red(24, left.Id, right.Id), (byte)85, (byte)95);
        Assert.InRange(await Red(36, left.Id, right.Id), (byte)0, (byte)1);
        Assert.InRange(await Red(36, top.Id), (byte)85, (byte)95);
        Assert.Equal(0, await Red(6, top.Id));
        Assert.InRange(await Red(6, asset.Id), (byte)85, (byte)95);
    }

    [Fact]
    public async Task PictureBindingComposesSelectedClipsInLayerOrderBeforeMasking()
    {
        var top = Image("top", SKColors.Red.WithAlpha(128));
        var bottom = Image("bottom", SKColors.Blue);
        var other = Image("cover", SKColors.Yellow);
        var white = Image("white", SKColors.White);
        var a = new Clip(Guid.NewGuid(), "a", ClipKind.Image, 0, 1) { AssetId = top.Id };
        var b = a with { Id = Guid.NewGuid(), AssetId = bottom.Id };
        var cover = a with { Id = Guid.NewGuid(), AssetId = other.Id };
        var source = NodeCatalog.Create("Image", 0, 0);
        var input = NodeCatalog.Create("Image", 0, 0) with { AssetId = white.Id };
        var mask = NodeCatalog.Create("Mask", 0, 0);
        var output = Subgraphs.Port(false, "结果", "Layer", 0, 0);
        var graph = new NodeGraph([source, input, mask, output],
        [
            new(input.Id, "layer", mask.Id, "input"), new(source.Id, "layer", mask.Id, "mask"),
            new(mask.Id, "layer", output.Id, "value")
        ]);
        var layers = new NodeGraph([source, output], [new(source.Id, "layer", output.Id, "value")]);
        ProjectAsset[] assets = [top, bottom, other, white];
        using var original = await Load(layers, source, [b.Id, a.Id], assets, Row(cover), Row(a), Row(b));
        using var result = await Render(original, 0);
        var pixel = result.GetPixel(3, 3);
        Assert.InRange(pixel.Red, (byte)126, (byte)129);
        Assert.InRange(pixel.Blue, (byte)126, (byte)129);
        using var reversed = await Load(layers, source, [a.Id, b.Id], assets, Row(cover), Row(b), Row(a));
        using var reordered = await Render(reversed, 0);
        Assert.Equal(SKColors.Blue, reordered.GetPixel(3, 3));
        using var masked = await Load(graph, source, [a.Id, b.Id], assets, Row(cover), Row(a), Row(b));
        using var composite = await Render(masked, 0);
        Assert.Equal(SKColors.White, composite.GetPixel(3, 3));
    }

    [Fact]
    public async Task LayerPropertiesFollowUppermostVisibleClipAfterReordering()
    {
        var a = new Clip(Guid.NewGuid(), "上", ClipKind.Shape, 0, 1)
        {
            Shape = new(), Transform = new() { AnchorX = .25 }
        };
        var b = a with { Id = Guid.NewGuid(), Transform = new() { AnchorX = .75 } };
        var source = NodeCatalog.Create("LayerProperties", 0, 0);
        var shader = NodeCatalog.Create("Shader", 0, 0) with
        {
            Source = "float motion; float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return float4(motion,0,0,1); }"
        };
        var output = Subgraphs.Port(false, "结果", "Layer", 0, 0);
        var graph = new NodeGraph([source, shader, output],
        [
            new(source.Id, "anchorX", shader.Id, "motion"), new(shader.Id, "layer", output.Id, "value")
        ]);
        using var original = await Load(graph, source, [a.Id, b.Id], [], Row(a), Row(b));
        using var first = await Render(original, 6);
        Assert.InRange(first.GetPixel(3, 3).Red, (byte)63, (byte)65);
        using var reordered = await Load(graph, source, [a.Id, b.Id], [], Row(b), Row(a));
        using var second = await Render(reordered, 6);
        Assert.InRange(second.GetPixel(3, 3).Red, (byte)190, (byte)192);
    }

    [Fact]
    public async Task MidiBindingUsesBothOverlappingSourceTimes()
    {
        var path = Path.Combine(fixture.DirectoryPath, "events.nvasset");
        await File.WriteAllTextAsync(path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":2,"TrackNames":["test"],"Notes":[{"Start":0,"End":0.5,"Track":0,"Pitch":48,"Velocity":0.62992126},{"Start":1,"End":1.5,"Track":0,"Pitch":72,"Velocity":0.62992126}],"BarCount":1}}""");
        var score = FixtureMedia.Import(fixture.DirectoryPath, path);
        var a = new Clip(Guid.NewGuid(), "a", ClipKind.Midi, 0, .5) { AssetId = score.Id };
        var b = a with { Id = Guid.NewGuid(), SourceIn = 1 };
        var source = NodeCatalog.Create("Midi", 0, 0);
        var bars = NodeCatalog.Create("Notes", 0, 0);
        var output = Subgraphs.Port(false, "结果", "Layer", 0, 0);
        var graph = new NodeGraph([source, bars, output],
        [
            new(source.Id, "notes", bars.Id, "notes"), new(bars.Id, "layer", output.Id, "value")
        ]);
        using var pipeline = await Load(graph, source, [a.Id, b.Id], [score], Row(a), Row(b));
        using var frame = await Render(pipeline, 15);
        Assert.Equal((byte)255, frame.GetPixel(64, 79).Red);
        Assert.Equal((byte)255, frame.GetPixel(64, 55).Red);
    }

    private ProjectAsset Image(string name, SKColor color)
    {
        var path = Path.Combine(fixture.DirectoryPath, name + ".png");
        using var image = new SKBitmap(4, 4);
        image.Erase(color);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return FixtureMedia.Import(fixture.DirectoryPath, path);
    }

    private static Track Row(Clip clip) => new(Guid.NewGuid(), clip.Name, TrackKind.Standard) { Clips = [clip] };

    private Task<FramePipeline> Load(NodeGraph graph, VisualNode node, Guid[] ids, ProjectAsset[] assets, params Track[] tracks)
    {
        var source = new GraphAsset(Guid.NewGuid(), "生成图", graph) { Kind = GraphKind.Generator };
        var key = node.Id.ToString("N");
        var effect = new EffectInstance(Guid.NewGuid(), source.Id)
        {
            Bindings = new() { [key] = ids[0] },
            AdditionalBindings = new() { [key] = ids[1..] }
        };
        var clip = new Clip(Guid.NewGuid(), "结果", ClipKind.Effect, 0, 2) { Generator = effect };
        var project = new ProjectDocument("绑定", 128, 128, new(60))
        {
            Graphs = [source], Sequence = new() { Tracks = [Row(clip), .. tracks] }, Assets = assets
        };
        return FramePipeline.LoadAsync(new(Path.Combine(fixture.DirectoryPath, "test.nvproj"), project), default, true);
    }

    private static async Task<SKBitmap> Render(FramePipeline pipeline, int index)
    {
        var draw = await pipeline.EvaluateAsync(new(index, new(60)), default);
        var image = new SKBitmap(128, 128);
        using var canvas = new SKCanvas(image);
        draw(canvas);
        return image;
    }

    public void Dispose() => fixture.Dispose();
}
