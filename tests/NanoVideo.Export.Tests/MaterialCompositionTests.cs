using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MaterialCompositionTests
{
    private static Track Solid(uint color) => new(Guid.NewGuid(), "Solid", TrackKind.Standard)
    {
        Clips = [new Clip(Guid.NewGuid(), "Solid", ClipKind.Shape, 0, 2) { Shape = new() { Fill = color } }]
    };

    private static async Task<SKColor> Render(ProjectDocument document, long frame = 0)
    {
        var directory = Directory.CreateTempSubdirectory("nv-material-");
        try
        {
            var file = new ProjectFile(Path.Combine(directory.FullName, "Layer.nvproj"), document);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            var draw = await pipeline.EvaluateAsync(new(frame, document.FrameRate), default);
            using var buffer = new SKBitmap(64, 64);
            using var canvas = new SKCanvas(buffer);
            draw(canvas);
            return buffer.GetPixel(32, 32);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task SiblingOrderUsesEverySlotAndOnlyExplicitlyNominatedMaterialQueues()
    {
        var red = Solid(0xFFFF0000);
        var green = Solid(0xFF00FF00);
        var empty = new Track(Guid.NewGuid(), "Empty", TrackKind.Standard) { Visible = false };
        var doc = new ProjectDocument("Order", 64, 64, new(30)) { Sequence = new() { Tracks = [red, empty, green] } };
        Assert.Equal(SKColors.Red, await Render(doc));
        var moved = doc with { Sequence = new() { Tracks = [green, empty, red] } };
        Assert.Equal(SKColors.Lime, await Render(moved));
        Assert.Equal(SKColors.Red, await Render(moved with { Sequence = new() { Tracks = [green, red with { RenderQueue = 800 }] } }));
        var order = new RenderOrder(doc.Sequence, _ => 900);
        Assert.Equal(300, order.Automatic(red));
        var id = Guid.NewGuid();
        var clip = green.Clips[0] with { Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(id) }] };
        Assert.Equal(100, order.Resolve(green, clip));
        clip = clip with { QueueSourceId = id };
        Assert.Equal(900, order.Resolve(green, clip));
        Assert.Equal(450, order.Resolve(green with { RenderQueue = 450 }, clip));
        Assert.Equal(10, order.Resolve(green with { RenderQueue = 450 }, clip with { RenderQueue = 10 }));
    }

    [Fact]
    public async Task MovingAMaterialCardReordersTheSamePassesInPreviewAndFrozenExport()
    {
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Swap", """
            Texture2D<float4> inputLayer;
            float swapRed;
            float4 PSMain(float4 pos : SV_Position) : SV_Target
            {
                float4 rgba = inputLayer.Load(int3(pos.xy, 0));
                return swapRed > 0.5 ? rgba.grba : rgba.rbga;
            }
            """, []) { Path = "Assets/Swap.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id);
        EffectInstance Swap(double red) => new(Guid.NewGuid(), Guid.Empty)
        {
            Role = EffectRole.MaterialEffect, Material = new(material.Id), Parameters = new() { ["swapRed"] = red }
        };
        var redGreen = Swap(1);
        var greenBlue = Swap(0);
        var track = Solid(0xFFFF0000);
        var clip = track.Clips[0] with { Effects = [redGreen, greenBlue] };
        var doc = new ProjectDocument("Order", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [track with { Clips = [clip] }] },
            Scripts = [shader],
            Resources = [new(material.Id, "Assets/Swap.nvmat", JsonSerializer.Serialize(material))]
        };
        await Check(doc, SKColors.Blue);
        var moved = ComponentOrder.Move(doc.Sequence, clip.Id, new("Effect", redGreen.Id), new("Effect", greenBlue.Id), false);
        await Check(doc with { Sequence = moved }, SKColors.Lime);

        static async Task Check(ProjectDocument document, SKColor expected)
        {
            var directory = Directory.CreateTempSubdirectory("nv-effect-order-");
            try
            {
                var file = ProjectCreationService.Create(directory.FullName, document);
                using var pipeline = await FramePipeline.LoadAsync(file, default, true);
                using var recording = await pipeline.RecordPreviewAsync(new(0, document.FrameRate), default, null);
                using var pixels = new SKBitmap(document.Width, document.Height);
                using var canvas = new SKCanvas(pixels);
                canvas.DrawPicture(recording);
                Assert.Equal(expected, pixels.GetPixel(32, 32));
                using var frozen = await VersionExport.FreezeAsync(file, true);
                var target = ExportTarget.Frame(Path.Combine(directory.FullName, "order.png"), 0);
                await VideoExport.RunFrozenAsync(frozen, target, default, null, true, false, null, null, null, null);
                using var exported = SKBitmap.Decode(target.FullPath);
                Assert.Equal(pixels.Pixels, exported.Pixels);
            }
            finally
            {
                directory.Delete(true);
            }
        }
    }

    [Fact]
    public async Task AdjustmentAppliesOrderedPassesToLowerPicturesOnlyAndEvaluatesOverridesAtLocalTime()
    {
        var shaderId = Guid.NewGuid();
        var id = Guid.NewGuid();
        var asset = new MaterialAsset(id, shaderId)
        {
            Values = new() { ["amount"] = [.9f] },
            Passes = [new(shaderId), new(shaderId) { EnabledBy = "EXTRA" }, new(shaderId)]
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(id),
            Parameters = new() { ["amount"] = .3 }
        };
        var adjustment = new Track(Guid.NewGuid(), "Color", TrackKind.Standard)
        {
            Clips = [new Clip(Guid.NewGuid(), "Grade", ClipKind.Adjustment, 0, 2) { Effects = [effect] }]
        };
        var red = Solid(0xFFFF0000);
        var doc = new ProjectDocument("Grade", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [adjustment, red] },
            Scripts = [new(shaderId, "Shader", "Grade", """
                #include "Common.hlsli"
                Texture2D<float4> inputLayer;
                float amount;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    float4 rgba = inputLayer.Load(int3(pos.xy, 0));
                    return float4(dim(rgba.r, amount), rgba.gba);
                }
                """, []) { Path = "Assets/FX/Grade.hlsl" }],
            Resources = [
                new(id, "Assets/Grade.nvmat", JsonSerializer.Serialize(asset)),
                new(Guid.NewGuid(), "Assets/FX/Common.hlsli", "float dim(float x, float factor) { return x * factor; }")
            ]
        };
        Assert.InRange((int)(await Render(doc)).Red, 22, 24);
        var mask = new LayerMask { Width = 10, Height = 10, OffsetX = 20 };
        ProjectDocument Masked(LayerMask value) => doc with
        {
            Sequence = TimelineProperties.ChangeClip(doc.Sequence, adjustment.Clips[0].Id, clip => clip with { Mask = value })
        };
        Assert.Equal(SKColors.Red, await Render(Masked(mask)));
        Assert.InRange((int)(await Render(Masked(mask with { Disabled = true }))).Red, 22, 24);
        var half = adjustment with
        {
            Clips = [adjustment.Clips[0] with { Transform = new() { Opacity = .5 } }]
        };
        var middle = await Render(doc with { Sequence = new() { Tracks = [half, red] } });
        Assert.InRange((int)middle.Red, 137, 141);
        Assert.Equal(255, middle.Alpha);
        var animated = effect with { Curves = [new("amount", [new(0, 0), new(1, 1)])] };
        var next = doc with { Sequence = TimelineProperties.ChangeEffect(doc.Sequence, effect.Id, _ => animated) };
        Assert.InRange((int)(await Render(next, 15)).Red, 63, 65);
        var lifted = PropertyBindings.Set(next.Sequence, new(effect.Id, "amount"),
            [new(Guid.NewGuid(), DriverOperation.Add) { Value = .25 }]);
        Assert.InRange((int)(await Render(next with { Sequence = lifted }, 15)).Red, 142, 145);
        var inherited = PropertyBindings.Set(TimelineProperties.ChangeEffect(doc.Sequence, effect.Id,
            item => item with { Parameters = [] }), new(effect.Id, "amount"),
            [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 }]);
        Assert.InRange((int)(await Render(doc with { Sequence = inherited })).Red, 50, 53);
        Assert.InRange((int)(await Render(next, 15)).Red, 63, 65);
        Assert.Equal(SKColors.Red, await Render(doc with { Sequence = new() { Tracks = [red, adjustment] } }));
        Assert.Equal(SKColors.Red, await Render(doc with { Sequence = new() { Tracks = [adjustment with { RenderQueue = 5 }, red] } }));
    }
}
