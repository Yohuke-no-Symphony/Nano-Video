using System.Runtime.InteropServices;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class TextCueShaderTests
{
    private static readonly TextTimingSnapshot text = new(Guid.NewGuid(), "A😀BC",
        [new(0, 1, 0, .5), new(1, 2, .75, 1.25) { Motion = 2 }, new(4, 1, 1.25, 2)], 1);

    [Fact]
    public void LogicalOffsetsAndHalfOpenWindowsRespectTrimSpeedAndGaps()
    {
        Assert.Equal(1, text.ActiveIndex);
        Assert.Equal(.5, text.Progress);
        var cue = text.FindByOffset(2)!.Value;
        Assert.Equal("😀", cue.Text);
        Assert.Equal(3, cue.End);
        Assert.Equal(2, cue.Motion);
        Assert.Equal(.25, cue.LocalTime.TotalSeconds);
        Assert.Equal(TextCuePhase.Active, cue.Phase);
        Assert.Equal(TextCuePhase.Before, text.Sample(2)!.Value.Phase);
        Assert.Equal(TextCuePhase.After, text.Sample(0)!.Value.Phase);
        Assert.Null(text.FindByOffset(3));
        Assert.Null(text.FindByOffset(-1));
        Assert.Null(text.Sample(3));
        Assert.Null(text.Sample(-1));
        Assert.Equal(-1, (text with { Time = .5 }).ActiveIndex);
        Assert.Equal(2, (text with { Time = 1.25 }).ActiveIndex);
        Assert.Null((text with { Time = 2 }).Current);
        var clip = new Clip(text.ClipId, "Trim", ClipKind.Text, 4, 3)
        {
            Text = new(text.Content) { Timing = [.. text.Cues] }, LocalOffset = .125, Speed = 2
        };
        var snapshot = TextTimingSnapshot.At(clip, .375)!;
        Assert.Equal(1, snapshot.Time);
        Assert.Equal(.5, snapshot.Progress);
        Assert.False(snapshot.Crossed(.125, false));
        Assert.True(snapshot.Crossed(.25, false));
        Assert.True(snapshot.Crossed(.5, true, 0));
        Assert.False(snapshot.Crossed(.5, true, 1));
    }

    [Theory]
    [InlineData("TextTiming", "progress", .5)]
    [InlineData("TextTiming", "index", 1)]
    [InlineData("TextCue", "duration", .5)]
    [InlineData("TextCue", "elapsed", .25)]
    [InlineData("TextCueRange", "value", 1)]
    [InlineData("TextCueProgress", "active", 1)]
    [InlineData("TextCueProgress", "before", 0)]
    [InlineData("TextCueEvent", "started", 1)]
    [InlineData("TextCueEvent", "ended", 0)]
    public async Task EffectAndShaderNodesAgreeOnSelectedCue(string kind, string port, double expected)
    {
        var frame = new FrameContext(2, new(2)) { Text = text };
        VisualNode Create(string prefix)
        {
            var node = NodeCatalog.Create(prefix + kind, 0, 0);
            if (kind != "TextTiming")
            {
                node = NodeInputs.WithValue(node, "cue", "1");
            }
            return kind == "TextCueRange" ? NodeInputs.WithValue(node, "motion", "2") : node;
        }
        var flow = Create("");
        var effect = new FlowProgram<string>(new([flow], []), flow.Id);
        Assert.Equal(expected, (double)(await effect.EvaluateAsync(frame, 2, port))!);

        var query = Create("Shader");
        var color = NodeCatalog.Create("ShaderVector4", 0, 0);
        var pixel = NodeCatalog.Create("ShaderPixel", 0, 0);
        var asset = new GraphAsset(Guid.NewGuid(), "Text", new([query, color, pixel],
        [
            new(query.Id, port, color.Id, "x"),
            new(color.Id, "value", pixel.Id, "color")
        ])) { Kind = GraphKind.Shader };
        var result = ShaderGraphs.Compile(asset);
        using var program = new MaterialProgram(result.Material, id => result.Sources[id], ShaderBackend.Cpu);
        Assert.Empty(program.Properties);
        Assert.False(program.UsesTextMap);
        using var bitmap = new SKBitmap(2, 2);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        program.Draw(canvas, new(2, 2), frame, null, null, new Dictionary<string, float[]>(), new Dictionary<string, SKImage>());
        Assert.InRange(bitmap.GetPixel(1, 1).Red, 255 * expected - 1, 255 * expected + 1);
    }

    [Fact]
    public void MapUsesLogicalClusterOffsetsAndClippingInsteadOfInterpolatingIds()
    {
        var layer = new TextLayer("A\u0301O")
        {
            Timing = [new(0, 2, 0, 1), new(2, 1, 1, 2)], FontSize = 32, Color = 0xFFFFFFFF
        };
        var snapshot = new TextTimingSnapshot(Guid.NewGuid(), layer.Content, [.. layer.Timing], 1);
        var size = new SKSizeI(192, 96);
        using var image = TextPass.CueMap(size, size, SKRect.Create(192, 96), layer, snapshot,
            transform: SKMatrix.CreateTranslation(20, 0));
        using var pixels = image.PeekPixels();
        var data = MemoryMarshal.Cast<byte, float>(pixels.GetPixelSpan());
        var seen = new HashSet<int>();
        for (var i = 0; i < data.Length; i += 4)
        {
            Assert.True(data[i] is 0 or 1 or 2);
            if (data[i + 1] > .1)
            {
                seen.Add((int)data[i]);
                var x = i / 4 % 192;
                Assert.True(data[i] == 1 ? x < 118 : x >= 113);
            }
        }
        Assert.Equal([1, 2], seen.Order());
        using var hidden = TextPass.CueMap(size, size, SKRect.Create(192, 96), layer with { Reveal = 0 }, snapshot);
        using var empty = hidden.PeekPixels();
        Assert.False(empty.GetPixelSpan().ContainsAnyExcept((byte)0));
    }
}
