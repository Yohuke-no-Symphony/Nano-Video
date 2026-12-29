using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MaterialRefreshTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedUniformsUseCurrentDefaultsAndSkipRetiredTextures(bool freeze)
    {
        var directory = Directory.CreateTempSubdirectory("nv-material-refresh-");
        try
        {
            var file = Create(directory, false);
            using var snapshot = freeze ? await VersionExport.FreezeAsync(file, true) : null;
            var source = snapshot?.File ?? file;
            var effect = Assert.Single(ProjectReferences.Effects(source.Document.Sequence));
            Assert.Contains("retired", effect.Material!.Textures.Keys);
            Assert.Single(effect.Curves);
            Assert.Single(effect.Drivers);
            var material = JsonSerializer.Deserialize<MaterialAsset>(source.Document.Resources.Single().Source)!;
            Assert.Contains("unused", material.Textures.Keys);
            Assert.Equal([.8f], material.Values["offset"]);
            using var pipeline = await FramePipeline.LoadAsync(source, default, true);
            var draw = await pipeline.EvaluateAsync(new(0, source.Document.FrameRate), default);
            using var buffer = new SKBitmap(64, 64);
            using var canvas = new SKCanvas(buffer);
            draw(canvas);
            var color = buffer.GetPixel(32, 32);
            Assert.InRange((int)color.Red, 63, 65);
            Assert.InRange((int)color.Green, 127, 129);
            Assert.InRange((int)color.Blue, 190, 192);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task MissingCurrentTextureStillBlocksOutput()
    {
        var directory = Directory.CreateTempSubdirectory("nv-material-refresh-");
        try
        {
            var file = Create(directory, true);
            await Assert.ThrowsAsync<InvalidDataException>(() => VersionExport.FreezeAsync(file, true));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static ProjectFile Create(DirectoryInfo directory, bool useTexture)
    {
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Values = new() { ["offset"] = [.8f], ["gain"] = [.75f] },
            Textures = new() { ["unused"] = Guid.NewGuid() }
        };
        var instance = new MaterialInstance(material.Id)
        {
            Textures = new() { ["retired"] = Guid.NewGuid() },
            Values = new() { ["gain"] = [.3f, .6f] }
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = instance,
            Parameters = new() { ["offset"] = .38 },
            Curves = [new("offset", [new(0, .9), new(1, .3)])],
            Drivers = new() { ["former"] = [new(Guid.NewGuid(), DriverOperation.Add)] }
        };
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 2) { Shape = new(), Effects = [effect] };
        var shader = useTexture
            ? "Texture2D<float4> retired; float4 PSMain() : SV_Target { return retired.Load(int3(0, 0, 0)); }"
            : """
              // @vector "Offset" default=(0.25,0.5)
              float2 offset;
              float gain;
              float4 PSMain() : SV_Target { return float4(offset, gain, 1); }
              """;
        return ProjectCreationService.Create(directory.FullName, new ProjectDocument("Refresh", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Test", TrackKind.Standard) { Clips = [clip] }] },
            Scripts = [new(material.ShaderId, "Shader", "Grade", shader, []) { Path = "Assets/Grade.hlsl" }],
            Resources = [new(material.Id, "Assets/Grade.nvmat", JsonSerializer.Serialize(material))]
        });
    }
}
