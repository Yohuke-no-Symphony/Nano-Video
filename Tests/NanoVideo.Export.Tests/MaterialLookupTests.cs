using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MaterialLookupTests
{
    private const string SHADER = """
        // @gradient "Palette"
        Texture2D<float4> palette;
        // @curve "Roll-off"
        Texture2D<float4> amount;
        SamplerState lookupMode;
        float4 PSMain() : SV_Target
        {
            float4 ink = palette.SampleLevel(lookupMode, float2(1.002, .5), 0);
            float mix = amount.Load(int3(130, 0, 0)).r;
            return float4(ink.r, mix, ink.b, 1);
        }
        """;

    [Fact]
    public void CopyRemapsExternalIdsWhileLookupValuesRemainIndependentAndOptional()
    {
        var shared = new MaterialInstance(Guid.NewGuid());
        var json = JsonSerializer.Serialize(shared);
        Assert.DoesNotContain("Gradients", json);
        Assert.DoesNotContain("Samplers", json);
        Assert.DoesNotContain("Curves", json);
        var prior = JsonSerializer.Deserialize<MaterialInstance>(json)!;
        var media = Guid.NewGuid();
        var other = Guid.NewGuid();
        var newMaterial = Guid.NewGuid();
        shared.SetTexture("main", media);
        shared.SetSampler("mode", "Point Clamp");
        shared.SetGradient("ramp", 0xFF112233, 0xFF556677);
        shared.SetCurve("wave", new Keyframe(0, .75), new Keyframe(1, 0));
        var duplicate = shared.Copy(id => id == media ? other : newMaterial);
        Assert.Equal(newMaterial, duplicate.MaterialId);
        Assert.Equal(other, duplicate.Textures["main"]);
        duplicate.Samplers!["mode"] = "Linear Repeat";
        duplicate.Gradients!["ramp"][0] = 0;
        duplicate.Curves!["wave"][0] = new(0, 0);
        Assert.Equal("Point Clamp", shared.Samplers!["mode"]);
        Assert.Equal(0xFF112233, shared.Gradients!["ramp"][0]);
        Assert.Equal(.75, shared.Curves!["wave"][0].Value);
        Assert.Null(prior.Gradients);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThreeUsesKeepDistinctLookupTablesAndSamplersAfterSeekAndSnapshot(bool freeze)
    {
        var root = Directory.CreateTempSubdirectory("nv-material-lookup-");
        try
        {
            var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Ink", SHADER, []) { Path = "Assets/Ink.hlsl" };
            var shared = new MaterialAsset(Guid.NewGuid(), shader.Id)
            {
                Gradients = new() { ["palette"] = [0xFFFF0000, 0xFF0000FF] },
                Curves = new() { ["amount"] = [new(0, 0), new(1, 0)] },
                Samplers = new() { ["lookupMode"] = "Point Clamp" }
            };
            var first = new MaterialInstance(shared.Id);
            var second = new MaterialInstance(shared.Id);
            second.SetSampler("lookupMode", "Point Repeat");
            second.SetCurve("amount", new Keyframe(0, 1), new Keyframe(1, 1));
            var third = new MaterialInstance(shared.Id);
            third.SetGradient("palette", 0xFFFF00FF, 0xFFFF00FF);
            Clip Shot(MaterialInstance instance, double start) => new(Guid.NewGuid(), "Shot", ClipKind.Shape, start, 1)
            {
                Shape = new(), Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = instance }]
            };
            var project = new ProjectDocument("Swatches", 64, 64, new(30))
            {
                Scripts = [shader],
                Resources = [new(shared.Id, "Assets/Ink.nvmat", JsonSerializer.Serialize(shared))],
                Sequence = new()
                {
                    Tracks = [new(Guid.NewGuid(), "Swatches", TrackKind.Standard)
                    {
                        Clips = [Shot(first, 0), Shot(second, 1), Shot(third, 2)]
                    }]
                }
            };
            var saved = ProjectCreationService.Create(root.FullName, project);
            var file = ProjectStore.Open(saved.Path);
            using var snapshot = freeze ? await VersionExport.FreezeAsync(file, true) : null;
            using var pipeline = await FramePipeline.LoadAsync(snapshot?.File ?? file, default, true);
            foreach (var (frame, expected) in new[] { (0, SKColors.Blue), (33, SKColors.Yellow), (75, SKColors.Magenta),
                         (37, SKColors.Yellow), (3, SKColors.Blue), (70, SKColors.Magenta) })
            {
                using var image = new SKBitmap(64, 64);
                using var canvas = new SKCanvas(image);
                var draw = await pipeline.EvaluateAsync(new(frame, new(30)), default);
                draw(canvas);
                Assert.Equal(expected, image.GetPixel(32, 32));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
