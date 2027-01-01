using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MaterialGraphTests
{
    private static ProjectDocument Graph(string property = "amount", string vectorProperty = "channels")
    {
        var shader = Guid.NewGuid();
        var material = Guid.NewGuid();
        var filter = EffectGraphs.Create(GraphKind.Filter, "Tint");
        var source = filter.Graph.Nodes.Single(n => n.Kind == "GraphInput");
        var output = filter.Graph.Nodes.Single(n => n.Kind == "GraphOutput");
        var load = NodeCatalog.Create("LoadMaterial", 0, 0) with { MaterialId = material };
        var scalar = NodeCatalog.Create("SetMaterialFloat", 0, 0) with { Settings = new() { ["Property"] = property } };
        var number = NodeCatalog.Create("Number", 0, 0) with { Settings = new() { ["value"] = "0.25" } };
        var vector = NodeCatalog.Create("SetMaterialVector", 0, 0) with { Settings = new() { ["Property"] = vectorProperty } };
        var combine = NodeCatalog.Create("CombineVector2", 0, 0) with { Settings = new() { ["x"] = "0.5", ["y"] = "0.75" } };
        var apply = NodeCatalog.Create("ApplyMaterial", 0, 0);
        filter = filter with
        {
            Graph = new([source, output, load, scalar, vector, apply, number, combine],
            [
                new(source.Id, "value", apply.Id, "input"),
                new(load.Id, "material", scalar.Id, "material"),
                new(number.Id, "value", scalar.Id, "value"),
                new(scalar.Id, "material", vector.Id, "material"),
                new(combine.Id, "value", vector.Id, "value"),
                new(vector.Id, "material", apply.Id, "material"),
                new(apply.Id, "layer", output.Id, "value")
            ])
        };
        var clip = new Clip(Guid.NewGuid(), "Solid", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFFFF0000 },
            Effects = [new(Guid.NewGuid(), filter.Id)]
        };
        return new("Tint", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new Track(Guid.NewGuid(), "Solid", TrackKind.Standard) { Clips = [clip] }] },
            Graphs = [filter],
            Scripts = [new(shader, "Shader", "Tint", """
                Texture2D<float4> inputLayer;
                float amount;
                float2 channels;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    float4 rgba = inputLayer.Load(int3(pos.xy, 0));
                    return float4(rgba.r * amount, channels.x, channels.y, rgba.a);
                }
                """, []) { Path = "Assets/Tint.hlsl" }],
            Resources = [new(material, "Assets/Tint.nvmat", JsonSerializer.Serialize(new MaterialAsset(material, shader)))]
        };
    }

    [Fact]
    public async Task GraphAppliesNumberAndVectorInputsToTheSourcePicture()
    {
        var doc = Graph();
        using var pipeline = await FramePipeline.LoadAsync(new("Tint.nvproj", doc), default, true);
        var draw = await pipeline.EvaluateAsync(new(0, doc.FrameRate), default);
        using var buffer = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(buffer);
        draw(canvas);
        var color = buffer.GetPixel(32, 32);
        Assert.InRange((int)color.Red, 63, 65);
        Assert.InRange((int)color.Green, 127, 129);
        Assert.InRange((int)color.Blue, 190, 192);
        Assert.Equal(255, color.Alpha);
    }

    [Theory]
    [InlineData("unknown", "channels")]
    [InlineData("amount", "amount")]
    public async Task RejectsUnknownOrMismatchedProperty(string property, string vectorProperty)
    {
        var doc = Graph(property, vectorProperty);
        using var pipeline = await FramePipeline.LoadAsync(new("Tint.nvproj", doc), default, true);
        var error = await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await pipeline.EvaluateAsync(new(0, doc.FrameRate), default));
        Assert.Contains(property, error.Message);
    }

    [Fact]
    public async Task WritingOneBranchDoesNotChangeItsSibling()
    {
        var load = NodeCatalog.Create("LoadMaterial", 0, 0) with { MaterialId = Guid.NewGuid() };
        var setter = NodeCatalog.Create("SetMaterialFloat", 0, 0) with
        {
            Settings = new() { ["Property"] = "amount", ["value"] = "0.5" }
        };
        var a = NodeCatalog.Create("ApplyMaterial", 0, 0);
        var b = NodeCatalog.Create("ApplyMaterial", 0, 0);
        var join = NodeCatalog.Create("Blend", 0, 0);
        var program = new FlowProgram<string>(new([load, setter, a, b, join],
        [
            new(load.Id, "material", setter.Id, "material"),
            new(setter.Id, "material", a.Id, "material"),
            new(load.Id, "material", b.Id, "material"),
            new(a.Id, "layer", join.Id, "bottom"),
            new(b.Id, "layer", join.Id, "top")
        ]), join.Id);
        Dictionary<Guid, MaterialInstance> instances = [];
        await program.EvaluateAsync(new(0, new(30)), 1, "layer", step =>
        {
            if (step.Node.Kind == "ApplyMaterial")
            {
                instances.Add(step.Node.Id, step.Material());
            }
            step.Set("layer", "picture");
            return ValueTask.CompletedTask;
        });
        Assert.Equal(.5f, Assert.Single(instances[a.Id].Values["amount"]));
        Assert.Empty(instances[b.Id].Values);
    }
}
