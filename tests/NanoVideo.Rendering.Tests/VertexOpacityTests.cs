using System.Text.Json;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class VertexOpacityTests
{
    [Fact]
    public void NewVertexInterpolatesCoverageAndLegacyMeshesRemainOpaque()
    {
        var id = Guid.NewGuid();
        var original = RigMesh.Grid(id, default, new(16, 16));
        var legacy = JsonSerializer.Deserialize<RigMesh>(JsonSerializer.Serialize(original).Replace(",\"Opacity\":1", ""));
        Assert.All(legacy!.Vertices, v => Assert.Equal(1, v.Opacity));
        original.Vertices[0] = original.Vertices[0] with { Opacity = 0 };
        var split = RigMeshTools.Insert(original, new(4, 8));
        Assert.Equal(.75, split.Vertices[^1].Opacity);
        var moved = RigMeshTools.Move(split, split.Vertices.Length - 1, new(4, 7), true);
        Assert.Equal(.75, moved.Vertices[^1].Opacity);
        var slot = new RigSlot(Guid.NewGuid(), "Feather", Guid.NewGuid(), moved);
        var rig = new RigAsset(Guid.NewGuid(), 16, 16) { Bones = [new(id, "Root", default, 1)], Slots = [slot] };
        _ = new RigBinding(rig);
        foreach (var value in new[] { double.NaN, -1, 1.001, double.PositiveInfinity })
        {
            moved.Vertices[0] = moved.Vertices[0] with { Opacity = value };
            Assert.Throws<InvalidDataException>(() => new RigBinding(rig));
        }
    }

    [Fact]
    public void VertexCoverageMultipliesTextureAndSlotAlphaOnRaster() => Check(null);

    [MetalFact]
    public void VertexCoverageMultipliesTextureAndSlotAlphaOnMetal() =>
        MetalTestContext.Run((context, _) => Check(context));

    private static void Check(GRContext? context)
    {
        using var pixels = new SKBitmap(1, 1);
        pixels.Erase(new SKColor(255, 0, 0, 128));
        using var texture = SKImage.FromBitmap(pixels);
        var root = new RigBone(Guid.NewGuid(), "Base", default, 8);
        var mesh = RigMesh.Grid(root.Id, default, new(32, 16));
        mesh.Vertices[0] = mesh.Vertices[0] with { Opacity = 0 };
        mesh.Vertices[2] = mesh.Vertices[2] with { Opacity = 0 };
        var slot = new RigSlot(Guid.NewGuid(), "Layer", Guid.NewGuid(), mesh);
        var asset = new RigAsset(Guid.NewGuid(), 32, 16) { Bones = [root], Slots = [slot] };
        var instance = new RigInstance(asset.Id).With(RigChannels.Opacity(slot.Id), .5);
        var binding = new RigBinding(asset);
        var info = new SKImageInfo(32, 16, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = context is null ? SKSurface.Create(info) : SKSurface.Create((GRRecordingContext)context, false, info);
        using var frame = new SKBitmap(info);
        surface.Canvas.Clear(SKColors.Transparent);
        new RigRenderer().Draw(surface.Canvas, SKRect.Create(32, 16), binding, binding.Evaluate(instance, 0),
            new Dictionary<Guid, SKImage> { [slot.ImageId] = texture });
        Assert.True(surface.ReadPixels(info, frame.GetPixels(), frame.RowBytes, 0, 0));
        Assert.InRange(frame.GetPixel(0, 8).Alpha, 0, 3);
        Assert.InRange(frame.GetPixel(15, 8).Alpha, 29, 33);
        Assert.InRange(frame.GetPixel(31, 8).Alpha, 61, 65);
        Assert.InRange(frame.GetPixel(31, 8).Red, 250, 255);
    }
}
