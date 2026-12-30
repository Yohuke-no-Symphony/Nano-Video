using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MaterialConsistencyTests
{
    private const string RED = "float4 PSMain() : SV_Target { return float4(1, 0, 0, 1); }";
    private const string SAMPLE = """
        Texture2D<float4> detail;
        float4 PSMain(float4 pos : SV_Position) : SV_Target
        {
            return detail.Load(int3(pos.xy, 0));
        }
        """;
    private const string LOOKUP = """
        // @curve "Tone"
        Texture2D<float4> detail;
        float4 PSMain() : SV_Target { return detail.Load(int3(32, 0, 0)); }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActivePassesRejectIncompatibleSharedDeclarationsButIgnoreDisabledStages(bool table)
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        string Shader(Guid id) => id == first
            ? table ? SAMPLE : "float detail; float4 PSMain() : SV_Target { return detail; }"
            : table ? LOOKUP :
                "float2 detail; float4 PSMain() : SV_Target { return float4(detail, 0, 1); }";
        var asset = new MaterialAsset(Guid.NewGuid(), first) { Passes = [new(first), new(second)] };
        var error = Assert.Throws<InvalidDataException>(() =>
        {
            using var invalid = new MaterialProgram(asset, Shader);
        });
        Assert.Equal(LanguageCatalog.Format("MaterialPassPropertyConflict", "detail", 1, table ? "Texture2D" : "float",
            2, table ? "Texture2D @curve" : "float2"), error.Message);
        using var active = new MaterialProgram(asset with { Passes = [new(first), new(second) { Enabled = false }] }, Shader);
        Assert.Equal("detail", Assert.Single(active.Properties).Name);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    public async Task ARewiredTextureNeedsNeitherTheOldFileNorItsDecoder(bool freeze, int input)
    {
        var directory = Directory.CreateTempSubdirectory("nv-pass-rewire-");
        try
        {
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var absent = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(directory.FullName, "retired.mp4"), true);
            var material = new MaterialAsset(Guid.NewGuid(), first)
            {
                Passes = [new(first), new(second) { Inputs = new() { ["detail"] = input } }],
                Textures = new() { ["detail"] = Guid.NewGuid() }
            };
            var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
            {
                Material = new(material.Id) { Textures = new() { ["detail"] = absent.Id } }
            };
            var document = Document(material, effect, Script(first, "Red", RED), Script(second, "Sample", SAMPLE)) with
            {
                Assets = [absent]
            };
            var file = ProjectCreationService.Create(directory.FullName, document);
            using var frozen = freeze ? await VersionExport.FreezeAsync(file, true) : null;
            if (frozen is not null)
            {
                Assert.Empty(frozen.File.Document.Assets);
            }
            using var pipeline = await FramePipeline.LoadAsync(frozen?.File ?? file, default, true);
            Assert.Equal(input < 0 ? SKColors.Blue : SKColors.Red, await Center(pipeline));
            Assert.Equal(absent.Id, effect.Material.Textures["detail"]);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void SharedTextureStillBindsIfOneActivePassNeedsItAndOnlyDeclaredInputsAreExposed()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var media = Guid.NewGuid();
        var alternate = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), first)
        {
            Passes = [new(first), new(second) { Inputs = new() { ["detail"] = 0 } }, new(first) { EnabledBy = "OPTIONAL" }],
            Textures = new() { ["detail"] = media }
        };
        using var program = new MaterialProgram(asset, id => id == first ? SAMPLE : """
            Texture2D<float4> inputLayerB;
            Texture2D<float4> detail;
            SamplerState pointSampler;
            float4 PSMain() : SV_Target
            {
                return detail.Sample(pointSampler, float2(.5,.5)) + inputLayerB.Load(int3(0,0,0));
            }
            """);
        Assert.Equal(["detail"], program.InputSlots(0));
        Assert.Equal(["detail", "inputLayerB"], program.InputSlots(1).Order());
        Assert.Empty(program.InputSlots(2));
        Assert.True(program.UsesTexture("detail"));
        Assert.False(program.UsesTexture("inputLayerB"));
        Assert.False(program.AcceptsNumeric("pointSampler", 1));
        Assert.Equal(media, Assert.Single(program.TextureBindings()).Value);
        var instance = new MaterialInstance(asset.Id) { Textures = new() { ["detail"] = alternate } };
        Assert.Equal(alternate, Assert.Single(program.TextureBindings(instance)).Value);
    }

    [Fact]
    public async Task AFormerTextureRouteCannotOverwriteANewCurveLookup()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), first)
        {
            Passes = [new(first), new(second) { Inputs = new() { ["detail"] = 0, ["retired"] = 99 } }],
            Curves = new() { ["detail"] = [new(0, 1), new(1, 1)] },
            Textures = new() { ["detail"] = Guid.NewGuid() }
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) };
        var document = Document(material, effect, Script(first, "Base", RED), Script(second, "Lookup", LOOKUP));
        using var pipeline = await FramePipeline.LoadAsync(new("Curve.nvproj", document), default, true);
        Assert.Equal(SKColors.White, await Center(pipeline));
        Assert.Equal(2, material.Passes[1].Inputs.Count);
        using var lookup = new MaterialProgram(material, id => id == first ? RED : LOOKUP);
        Assert.Empty(lookup.InputSlots(1));
        Assert.Empty(lookup.TextureBindings());
        var badRoute = material with { Passes = [new(first), new(second) { Inputs = new() { ["detail"] = 1 } }] };
        Assert.Throws<InvalidDataException>(() =>
        {
            using var rejected = new MaterialProgram(badRoute, id => id == first ? RED : SAMPLE);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PropertyReadsUseTheCurrentVectorWhenOldScalarValuesAndCurvesSurvive(bool baked)
    {
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader) { Values = new() { ["position"] = [.9f] } };
        var id = Guid.NewGuid();
        var track = new AnimationCurve("position", [new(0, .8), new(1, .6)]);
        var effect = new EffectInstance(id, Guid.Empty)
        {
            Material = new(material.Id) { Values = new() { ["position"] = [.125f] } },
            Parameters = new() { ["position"] = .3 },
            Curves = [track],
            Bakes = baked ? new() { ["position"] = [new(new(0, 1), [track])] } : [],
            Drivers = new()
            {
                ["green"] = [new(Guid.NewGuid(), DriverOperation.Replace) { Source = new(id, "position"), Channel = 1 }]
            }
        };
        var document = Document(material, effect, Script(shader, "Position", """
            // @vector "Position" default=(0.25,0.5)
            float2 position;
            float green;
            float4 PSMain() : SV_Target { return float4(position.x, green, position.y, 1); }
            """));
        using var pipeline = await FramePipeline.LoadAsync(new("Vector.nvproj", document), default, true);
        var frame = pipeline.PropertyInputs(document).At(0);
        Assert.Equal(.8, new FramePropertySet(document).At(0).Read(id, "position").Scalar);
        Assert.Equal(new PropertyValue(.25, .5), frame.Read(id, "position"));
        Assert.Equal(.5, frame.Read(id, "green").Scalar);
        var pixel = await Center(pipeline);
        Assert.InRange((int)pixel.Red, 63, 65);
        Assert.InRange((int)pixel.Green, 127, 129);
        Assert.Equal(pixel.Blue, pixel.Green);
        Assert.Equal(.8, effect.Curves[0].Keys[0].Value);
    }

    [Fact]
    public async Task SwitchingShaderOnTheSameMaterialKeepsCompatibleValuesAndAnimationAndRestoresTheOldShape()
    {
        var first = Script(Guid.NewGuid(), "First", """
            float gain;
            float strength;
            float pulse;
            float bias;
            float4 PSMain() : SV_Target { return float4(gain, strength, pulse + bias, 1); }
            """);
        var second = Script(Guid.NewGuid(), "Second", """
            // @vector "Offset" default=(0.5,0.625)
            float2 bias;
            float pulse;
            float strength;
            float gain;
            float4 PSMain() : SV_Target { return float4(pulse + bias.x, gain, strength, 1); }
            """);
        var material = new MaterialAsset(Guid.NewGuid(), first.Id)
        {
            Values = new() { ["gain"] = [.375f], ["strength"] = [.1f], ["bias"] = [.4f] }
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Role = EffectRole.MaterialEffect,
            Material = new(material.Id) { Values = new() { ["strength"] = [.75f] } },
            Parameters = new() { ["bias"] = .125 },
            Curves = [new("pulse", [new(0, .125), new(1, .375)])]
        };
        var original = Document(material, effect, first, second);
        var switched = Switch(original, second.Id);
        var restored = Switch(switched, first.Id);
        using var initial = await FramePipeline.LoadAsync(new("Swap.nvproj", original), default, true);
        var start = await Center(initial);
        var end = await Center(initial, 30);
        Assert.InRange((int)start.Red, 95, 97);
        Assert.InRange((int)start.Green, 190, 192);
        Assert.InRange((int)start.Blue, 63, 65);
        Assert.InRange((int)end.Blue, 127, 129);
        Assert.False(initial.TryUpdateVisuals(switched));

        using var next = await FramePipeline.LoadAsync(new("Swap.nvproj", switched), default, true);
        var changed = await Center(next);
        Assert.Equal(start.Red, changed.Green);
        Assert.Equal(start.Green, changed.Blue);
        Assert.InRange((int)changed.Red, 158, 160);
        Assert.InRange((int)(await Center(next, 30)).Red, 222, 224);
        using var back = await FramePipeline.LoadAsync(new("Swap.nvproj", restored), default, true);
        Assert.Equal(start, await Center(back));
        Assert.Equal(end, await Center(back, 30));

        static ProjectDocument Switch(ProjectDocument document, Guid shaderId)
        {
            var resource = Assert.Single(document.Resources);
            var asset = JsonSerializer.Deserialize<MaterialAsset>(resource.Source)!;
            var source = JsonSerializer.Serialize(asset with { ShaderId = shaderId });
            return document with { Resources = [resource with { Source = source }] };
        }
    }

    [Fact]
    public async Task ACompatibleInstanceValueWinsOverRetiredTypesWhileNewNonNumericInputsAreUnavailable()
    {
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader) { Values = new() { ["position"] = [.1f, .2f] } };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(material.Id) { Values = new() { ["position"] = [.75f, .5f] } },
            Parameters = new() { ["position"] = .9, ["pointSampler"] = .7, ["retired"] = .4 },
            Curves = [new("position", [new(0, .8), new(1, .6)])]
        };
        var document = Document(material, effect, Script(shader, "Position", """
            Texture2D<float4> inputLayer;
            SamplerState pointSampler;
            float2 position;
            float4 PSMain() : SV_Target
            {
                return float4(position, inputLayer.Sample(pointSampler, position).b, 1);
            }
            """));
        using var pipeline = await FramePipeline.LoadAsync(new("Graph.nvproj", document), default, true);
        var frame = pipeline.PropertyInputs(document).At(0);
        Assert.Equal(new PropertyValue(.75, .5), frame.Read(effect.Id, "position", .9));
        Assert.False(frame.TryRead(effect.Id, "pointSampler", out _, out var message));
        Assert.Contains("pointSampler", message);
        Assert.False(frame.TryRead(effect.Id, "retired", out _, out _));
        var pixel = await Center(pipeline);
        Assert.InRange((int)pixel.Red, 190, 192);
        Assert.InRange((int)pixel.Green, 127, 129);
        Assert.Equal(255, pixel.Blue);
    }

    private static ScriptAsset Script(Guid id, string name, string source) =>
        new(id, "Shader", name, source, []) { Path = $"Assets/{name}.hlsl" };

    private static ProjectDocument Document(MaterialAsset material, EffectInstance effect, params ScriptAsset[] shaders)
    {
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFF0000FF }, Effects = [effect]
        };
        return new("Passes", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] }] },
            Scripts = shaders, Resources = [new(material.Id, "Assets/Effect.nvmat", JsonSerializer.Serialize(material))]
        };
    }

    private static async Task<SKColor> Center(FramePipeline pipeline, long frame = 0)
    {
        var draw = await pipeline.EvaluateAsync(new(frame, new(30)), default);
        using var image = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(image);
        draw(canvas);
        return image.GetPixel(32, 32);
    }
}
