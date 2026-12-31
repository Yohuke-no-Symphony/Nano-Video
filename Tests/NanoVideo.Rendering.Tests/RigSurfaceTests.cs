using System.Diagnostics;
using NanoVideo.Core.Projects;
using SkiaSharp;
using Xunit.Abstractions;

namespace NanoVideo.Rendering.Tests;

public sealed class RigSurfaceTests(ITestOutputHelper output)
{
    [Fact]
    public void UnrestrictedMeshPreservesAlphaAndSlotOrderOnRaster()
    {
        using var pixels = Draw(null);
        Assert.Equal(0, pixels.GetPixel(0, 0).Alpha);
        var overlap = pixels.GetPixel(540, 540);
        Assert.Equal(255, overlap.Alpha);
        Assert.InRange(overlap.Red, 126, 129);
        Assert.InRange(overlap.Blue, 126, 129);
    }

    [Fact]
    public void AuthoringIndicesAboveUshortRemainAddressable()
    {
        using var texture = new SKBitmap(1, 1);
        texture.Erase(SKColors.Red);
        using var image = SKImage.FromBitmap(texture);
        using var pixels = new SKBitmap(16, 16);
        using var canvas = new SKCanvas(pixels);
        canvas.Clear(SKColors.Transparent);
        const int LAST = ushort.MaxValue + 1;
        var positions = new Vector2[LAST + 1];
        positions[1] = new(16, 0);
        positions[LAST] = new(0, 16);
        var uv = new Vector2[positions.Length];
        uv[1] = new(1, 0);
        uv[LAST] = new(0, 1);
        TexturedTriangles.Draw(canvas, image, positions, uv, [0, 1, LAST]);
        Assert.Equal(SKColors.Red, pixels.GetPixel(3, 3));
        Assert.Equal(0, pixels.GetPixel(14, 14).Alpha);
    }

    [MetalFact]
    public void TwoBoneMeshAgreesWithRasterOnMetal()
    {
        using var cpu = Draw(null);
        MetalTestContext.Run((context, name) =>
        {
            output.WriteLine(name);
            using var gpu = Draw(context);
            var left = cpu.GetPixelSpan();
            var right = gpu.GetPixelSpan();
            long total = 0;
            for (var i = 0; i < left.Length; i++)
            {
                total += Math.Abs((int)left[i] - right[i]);
            }
            var error = (double)total / left.Length;
            output.WriteLine($"Mean absolute premultiplied RGBA8 difference {error:F6}");
            Assert.InRange(error, 0, .25);
        });
    }

    private SKBitmap Draw(GRContext? context)
    {
        const int WIDTH = 1920;
        const int HEIGHT = 1080;
        const int SAMPLES = 12;
        static SKImage Texture(SKColor color)
        {
            using var bitmap = new SKBitmap(320, 180);
            using var canvas = new SKCanvas(bitmap);
            using var brush = new SKPaint { Color = color, IsAntialias = true };
            canvas.Clear(SKColors.Transparent);
            canvas.DrawRoundRect(new SKRect(60, 65, 260, 115), 25, 25, brush);
            return SKImage.FromBitmap(bitmap);
        }
        using var blue = Texture(SKColors.Blue);
        using var red = Texture(SKColors.Red);
        var first = new RigBone(Guid.NewGuid(), "First", new(540, 540), 400);
        var second = new RigBone(Guid.NewGuid(), "Second", new(400, 0), 400) { ParentId = first.Id };
        var ik = new RigIk(Guid.NewGuid(), "Tip", second.Id, new(1200, 700));
        var asset = new RigAsset(Guid.NewGuid(), WIDTH, HEIGHT) { Bones = [first, second], Constraints = [ik] };
        var mesh = RigMeshTools.Insert(RigMesh.Grid(first.Id, default, new(WIDTH, HEIGHT), 16, 9), new(937, 545));
        mesh = RigMeshTools.Auto(mesh, new(asset), new HashSet<Guid>());
        var back = new RigSlot(Guid.NewGuid(), "Blue", Guid.NewGuid(), mesh);
        var front = new RigSlot(Guid.NewGuid(), "Red", Guid.NewGuid(), mesh);
        var binding = new RigBinding(asset with { Slots = [back, front] });
        var instance = new RigInstance(asset.Id).With(RigChannels.Opacity(front.Id), .5);
        var renderer = new RigRenderer();
        Dictionary<Guid, SKImage> images = new() { [front.ImageId] = red, [back.ImageId] = blue };
        var info = new SKImageInfo(WIDTH, HEIGHT, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = context is null ? SKSurface.Create(info) : SKSurface.Create((GRRecordingContext)context, false, info);
        Assert.NotNull(surface);
        Assert.Equal(context?.Backend, surface.Context?.Backend);
        var pixels = new SKBitmap(info);
        void Render(int index)
        {
            var target = instance.With(RigChannels.Target(ik.Id), ik.Target + new Vector2(index * 5, 0));
            var frame = binding.Evaluate(target, 0);
            surface.Canvas.Clear(SKColors.Transparent);
            renderer.Draw(surface.Canvas, SKRect.Create(WIDTH, HEIGHT), binding, frame, images);
            Assert.True(surface.ReadPixels(info, pixels.GetPixels(), pixels.RowBytes, 0, 0));
        }
        Render(0);
        var timer = Stopwatch.StartNew();
        var initial = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < SAMPLES; i++)
        {
            Render(i);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - initial;
        timer.Stop();
        output.WriteLine($"{context?.Backend.ToString() ?? "CPU"} {WIDTH}x{HEIGHT} · {SAMPLES} frames including full readback · " +
            $"{timer.Elapsed.TotalMilliseconds / SAMPLES:F3} ms/frame · {allocated / SAMPLES} managed bytes/frame");
        return pixels;
    }
}
