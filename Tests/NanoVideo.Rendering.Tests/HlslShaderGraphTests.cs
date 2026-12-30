using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslShaderGraphTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedStructuredBuffersCanBeTransientOrRetainElementHistory(bool retain)
    {
        var previous = ShaderGraphs.CreateNode("ShaderBufferHistory", 0, 0);
        var read = ShaderGraphs.CreateNode("ShaderBufferRead", 0, 0);
        var add = ShaderGraphs.CreateNode("ShaderAdd", 0, 0);
        var color = ShaderGraphs.Property("Ink", "Vector4", 0, 0) with { Settings = new() { ["Default"] = "(.125,0,0,.25)" } };
        var compute = NodeInputs.WithValue(ShaderGraphs.CreateNode("ShaderComputeBuffer", 0, 0), "count", "17");
        var sample = ShaderGraphs.CreateNode("ShaderBufferRead", 0, 0);
        var pixel = ShaderGraphs.CreateNode("ShaderPixel", 0, 0);
        var edges = new List<Connection>
        {
            new(compute.Id, "buffer", sample.Id, "buffer"),
            new(sample.Id, "value", pixel.Id, "color")
        };
        if (retain)
        {
            edges.AddRange([
                new(previous.Id, "buffer", read.Id, "buffer"), new(read.Id, "value", add.Id, "a"),
                new(color.Id, "value", add.Id, "b"), new(add.Id, "value", compute.Id, "color")
            ]);
        }
        else
        {
            edges.Add(new(color.Id, "value", compute.Id, "color"));
        }
        var asset = new GraphAsset(Guid.NewGuid(), "Buffers", new([previous, read, add, color, compute, sample, pixel],
            [.. edges])) { Kind = GraphKind.Shader };
        var result = ShaderGraphs.Compile(asset);
        using var program = new MaterialProgram(result.Material, id => result.Sources[id], ShaderBackend.Cpu);
        Assert.Equal(retain, program.UsesHistory);
        using var history = new ShaderHistory();
        using var bitmap = new SKBitmap(17, 1);
        using var canvas = new SKCanvas(bitmap);
        var values = new Dictionary<string, float[]>();
        var images = new Dictionary<string, SKImage>();
        program.Advance(new(17, 1), new(0, new(30)), null, null, values, images, history);
        canvas.Clear(SKColors.Black);
        program.Draw(canvas, new(17, 1), new(1, new(30)), null, null, values, images, history: history);
        var expected = retain ? 64 : 32;
        Assert.All(bitmap.Pixels, pixel => Assert.InRange((int)pixel.Red, expected - 1, expected + 1));
    }

    [Fact]
    public void NestedCallsDoNotShareDefaultsOrDuplicateFunctionDefinitions()
    {
        var color = ShaderGraphs.Port(true, "Color", "Vector4", 0, 0);
        var amount = ShaderGraphs.Port(true, "Amount", "Number", 0, 0);
        var call = ShaderGraphs.Function(ShaderGraphs.CreateNode("ShaderFunction", 0, 0),
            "float4 Gain(float4 color, float amount) { return color * amount; }", "Gain");
        var output = ShaderGraphs.Port(false, "Result", "Vector4", 0, 0);
        var gain = new GraphAsset(Guid.NewGuid(), "Gain", new([color, amount, call, output],
        [
            new(color.Id, "value", call.Id, "color"),
            new(amount.Id, "value", call.Id, "amount"),
            new(call.Id, "value", output.Id, "value")
        ])) { Kind = GraphKind.ShaderSubgraph };
        var first = NodeInputs.WithValue(Subgraphs.Instance(gain, 0, 0), amount.Id.ToString("N"), ".25");
        var second = NodeInputs.WithValue(Subgraphs.Instance(gain, 0, 0), amount.Id.ToString("N"), ".5");
        var combine = ShaderGraphs.CreateNode("ShaderAdd", 0, 0);
        var wrapper = ShaderGraphs.CreateSubgraph("Pair");
        var input = wrapper.Graph.Nodes[0];
        var combined = wrapper.Graph.Nodes[1];
        wrapper = wrapper with
        {
            Graph = new([input, first, second, combine, combined],
            [
                new(input.Id, "value", first.Id, color.Id.ToString("N")),
                new(input.Id, "value", second.Id, color.Id.ToString("N")),
                new(first.Id, output.Id.ToString("N"), combine.Id, "a"),
                new(second.Id, output.Id.ToString("N"), combine.Id, "b"),
                new(combine.Id, "value", combined.Id, "value")
            ])
        };
        var property = ShaderGraphs.Property("Tint", "Vector4", 0, 0);
        var read = GraphBlackboard.Read(property, 0, 0);
        var pair = Subgraphs.Instance(wrapper, 0, 0);
        var pixel = ShaderGraphs.CreateNode("ShaderPixel", 0, 0);
        var asset = new GraphAsset(Guid.NewGuid(), "Nested", new([pixel, pair, property, read],
        [
            new(read.Id, "value", pair.Id, input.Id.ToString("N")),
            new(pair.Id, combined.Id.ToString("N"), pixel.Id, "color")
        ])) { Kind = GraphKind.Shader };
        ShaderGraphs.ValidateSubgraph(wrapper, definitions: [gain]);
        var result = ShaderGraphs.Compile(asset, definitions: [gain, wrapper, asset]);
        Assert.Single(result.Uniforms);
        Assert.Equal(property.Id, result.Uniforms[ShaderGraphs.UniformName(property)]);
        using var program = new MaterialProgram(result.Material, id => result.Sources[id], ShaderBackend.Cpu);
        Assert.False(program.UsesInput);
        using var bitmap = new SKBitmap(2, 1);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        program.Draw(canvas, new(2, 1), new(0, new(30)), null, null,
            new Dictionary<string, float[]> { [ShaderGraphs.UniformName(property)] = [1, 0, 0, 1] },
            new Dictionary<string, SKImage>());
        Assert.InRange(bitmap.GetPixel(0, 0).Red, 190, 192);
        Assert.Throws<InvalidDataException>(() => ShaderGraphs.Compile(asset, definitions: [wrapper]));
        Assert.Throws<InvalidDataException>(() => ShaderGraphs.Compile(asset,
            definitions: [wrapper, gain with { Kind = GraphKind.Subgraph }]));
        Assert.Throws<InvalidDataException>(() => Subgraphs.Expand(new([pair], []), [wrapper, gain]));
        Assert.Throws<InvalidDataException>(() => ShaderGraphs.ValidateSubgraph(wrapper with
        {
            Graph = wrapper.Graph with { Nodes = [.. wrapper.Graph.Nodes, pixel] }
        }, definitions: [gain]));
        Assert.Contains("ShaderVertex", ShaderGraphs.ForStage(ShaderGraphStage.Vertex));
        Assert.DoesNotContain("ShaderVertex", ShaderGraphs.ForStage(ShaderGraphStage.Pixel));
        Assert.DoesNotContain("ShaderHistory", ShaderGraphs.ForStage(ShaderGraphStage.Subgraph));
        Assert.Contains("ShaderHistory", ShaderGraphs.ForStage(ShaderGraphStage.Compute));
    }

    [Fact]
    public void GeneratedMeshUsesStablePublicVectorAndFunctionSource()
    {
        var asset = ShaderGraphs.Create("Wave");
        var vertex = asset.Graph.Nodes.Single(n => n.Kind == "ShaderVertex");
        var position = asset.Graph.Nodes.Single(n => n.Kind == "ShaderPosition");
        var offset = ShaderGraphs.Property("Offset", "Vector2", 0, 0);
        var shift = GraphBlackboard.Read(offset, 0, 0);
        var script = Guid.NewGuid();
        const string SOURCE = "float2 Shift(float2 original, float2 delta) { return original + delta; }";
        var function = ShaderGraphs.Function(ShaderGraphs.CreateNode("ShaderFunction", 0, 0) with { ScriptId = script },
            SOURCE, "Shift");
        var graph = asset with
        {
            Graph = new([.. asset.Graph.Nodes, offset, shift, function],
            [
                .. asset.Graph.Connections.Where(c => c.Input != "position"),
                new(position.Id, "value", function.Id, "original"),
                new(shift.Id, "value", function.Id, "delta"),
                new(function.Id, "value", vertex.Id, "position")
            ])
        };
        var result = ShaderGraphs.Compile(graph, id => id == script ? SOURCE : throw new InvalidDataException());
        var key = ShaderGraphs.UniformName(offset);
        Assert.Equal(offset.Id, result.Uniforms[key]);
        var linked = result.Bind(new(Guid.NewGuid(), graph.Id) { Values = new() { [key] = [.5f, 0] } });
        using var program = new MaterialProgram(linked, id => result.Sources[id], ShaderBackend.Cpu);
        Assert.Equal("Offset", Assert.Single(program.Properties, p => p.IsNumeric).Title);
        using var original = new SKBitmap(8, 8);
        original.Erase(SKColors.Lime);
        using var input = SKImage.FromBitmap(original);
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Blue);
        program.Draw(canvas, new(8, 8), new(0, new(30)), input, null, new Dictionary<string, float[]>(),
            new Dictionary<string, SKImage>());
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(0, 1));
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(3, 1));

        var missing = Assert.Throws<InvalidDataException>(() => ShaderGraphs.Compile(graph, _ => "float Shift() { return 0; }"));
        Assert.Equal(function.Id, missing.Data["NodeId"]);
    }

    [Fact]
    public void GeneratedComputeTextureUsesHistoryAndColorInput()
    {
        var old = ShaderGraphs.CreateNode("ShaderHistory", 0, 0);
        var previous = ShaderGraphs.CreateNode("ShaderSample", 0, 0);
        var add = ShaderGraphs.CreateNode("ShaderAdd", 0, 0);
        var color = ShaderGraphs.Property("Ink", "Vector4", 0, 0) with { Settings = new() { ["Default"] = "(.125,0,0,.25)" } };
        var compute = ShaderGraphs.CreateNode("ShaderCompute", 0, 0);
        var sample = ShaderGraphs.CreateNode("ShaderSample", 0, 0);
        var pixel = ShaderGraphs.CreateNode("ShaderPixel", 0, 0);
        var asset = new GraphAsset(Guid.NewGuid(), "Trails", new([pixel, sample, compute, old, previous, color, add],
        [
            new(old.Id, "texture", previous.Id, "texture"),
            new(previous.Id, "value", add.Id, "a"),
            new(color.Id, "value", add.Id, "b"),
            new(add.Id, "value", compute.Id, "color"),
            new(compute.Id, "texture", sample.Id, "texture"),
            new(sample.Id, "value", pixel.Id, "color")
        ])) { Kind = GraphKind.Shader };
        var result = ShaderGraphs.Compile(asset);
        using var program = new MaterialProgram(result.Material, id => result.Sources[id], ShaderBackend.Cpu);
        Assert.True(program.UsesHistory);
        Assert.Equal("Ink", Assert.Single(program.Properties, p => p.IsNumeric).Title);
        using var history = new ShaderHistory();
        using var bitmap = new SKBitmap(4, 2);
        using var canvas = new SKCanvas(bitmap);
        var values = new Dictionary<string, float[]>();
        var images = new Dictionary<string, SKImage>();
        program.Advance(new(4, 2), new(0, new(30)), null, null, values, images, history);
        canvas.Clear(SKColors.Black);
        program.Draw(canvas, new(4, 2), new(1, new(30)), null, null, values, images, history: history);
        Assert.All(bitmap.Pixels, pixel => Assert.InRange(pixel.Red, 63, 65));
    }

    [Fact]
    public void InvalidShaderConnectionIdentifiesTheDestinationNode()
    {
        var asset = ShaderGraphs.Create("Invalid");
        var pixel = asset.Graph.Nodes.Single(n => n.Kind == "ShaderPixel");
        var uv = asset.Graph.Nodes.Single(n => n.Kind == "ShaderUV");
        var graph = asset.Graph with
        {
            Connections = [.. asset.Graph.Connections.Where(c => c.To != pixel.Id), new(uv.Id, "value", pixel.Id, "color")]
        };
        var error = Assert.Throws<InvalidDataException>(() => ShaderGraphs.Compile(asset with { Graph = graph }));
        Assert.Equal(pixel.Id, error.Data["NodeId"]);
    }
}
