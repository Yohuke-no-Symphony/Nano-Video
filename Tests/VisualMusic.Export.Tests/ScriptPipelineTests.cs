using SkiaSharp;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Graph;
using VisualMusic.Scripting;

namespace VisualMusic.Export.Tests;

public sealed class ScriptPipelineTests
{
    [Fact]
    public async Task UntrustedCodeCannotRunAndChangingSourceInvalidatesTrust()
    {
        var draw = NodeCatalog.Create("Draw", 0, 0) with { Source = ScriptLanguage.DefaultSource("Draw") };
        var output = Subgraphs.Port(false, "输出", "Layer", 320, 0);
        NodeGraph graph = new([draw, output], [new(draw.Id, "layer", output.Id, "value")]);
        var asset = new GraphAsset(Guid.NewGuid(), "脚本绘制", graph) { Kind = GraphKind.Generator };
        var layer = new Track(Guid.NewGuid(), "绘制", TrackKind.Visual)
        {
            Clips = [new(Guid.NewGuid(), "脚本", ClipKind.Effect, 0, 1) { Generator = new(Guid.NewGuid(), asset.Id) }]
        };
        var file = new ProjectFile(Path.GetFullPath("test.vmusic"), ProjectDocument.CreateDefault("脚本") with
        {
            Graphs = [asset], Sequence = new() { Tracks = [layer] }
        });
        var trust = new ScriptTrust();
        Assert.False(trust.Allows(graph));
        await Assert.ThrowsAsync<InvalidOperationException>(() => FramePipeline.LoadAsync(file, default));
        trust.Allow(graph);
        Assert.False(trust.Allows(graph with { Nodes = [draw with { Source = draw.Source + " " }, output] }));
        using var pipeline = await FramePipeline.LoadAsync(file, default, trust.Allows(graph));
        using var bitmap = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bitmap);
        var render = await pipeline.EvaluateAsync(new(12, new(60)), default);
        render(canvas);
        Assert.True(bitmap.Pixels.Distinct().Take(2).Count() == 2);
    }
}
