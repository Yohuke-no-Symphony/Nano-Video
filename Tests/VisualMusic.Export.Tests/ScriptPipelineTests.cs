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
        var output = NodeCatalog.Create("Output", 0, 0);
        NodeGraph graph = new([draw, output], [new(draw.Id, "layer", output.Id, "layer")]);
        var file = new ProjectFile(Path.GetFullPath("test.vmusic"), ProjectDocument.CreateDefault("脚本") with { Graph = graph });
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
