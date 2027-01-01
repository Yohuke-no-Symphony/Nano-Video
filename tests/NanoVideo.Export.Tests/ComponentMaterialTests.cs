using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class ComponentMaterialTests
{
    [Fact]
    public async Task WritesOverrideDriversForOneFrameAndKeepSharedMaterialSlotsIndependentInPreviewAndExport()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Fade", """
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Projects;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Light/Fade")]
            public sealed class Fade
            {
                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    var seconds = (double)frame.ClipSeconds;
                    if (seconds < 1)
                    {
                        inputs.Material.SetFloat("intensity", seconds);
                        inputs.Materials[1].SetFloat("intensity", .6);
                        inputs.Materials[1].SetColor("wash", 0xFFFF0000);
                        inputs.Materials[1].SetVector("weights", new Vector2(0, 1));
                    }
                }
            }
            """, []) { Path = "Assets/Fade.cs" };
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Light", """
            Texture2D<float4> inputLayer;
            float intensity;
            float4 wash;
            float2 weights;
            float4 PSMain(float4 pos : SV_Position) : SV_Target
            {
                float4 source = inputLayer.Load(int3(pos.xy, 0));
                // The final red and green channels expose the first and second slot independently.
                return float4(source.g, intensity, wash.r * weights.y, source.a);
            }
            """, []) { Path = "Assets/Light.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id) { Values = new() { ["intensity"] = [.4f] } };
        var first = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Role = EffectRole.ContentMaterial, Material = new(material.Id),
            Drivers = new() { ["intensity"] = [new(Guid.NewGuid(), DriverOperation.Replace) { Value = .2 }] }
        };
        var second = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Role = EffectRole.MaterialEffect, Material = new(material.Id)
        };
        var clip = new Clip(Guid.NewGuid(), "Light", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFFFFFFFF }, Effects = [first, second], Components = [new(Guid.NewGuid(), script.Id)]
        };
        var document = new ProjectDocument("Light", 32, 32, new(10))
        {
            Scripts = [script, shader],
            Resources = [new(material.Id, "Assets/Light.nvmat", JsonSerializer.Serialize(material))],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Light", TrackKind.Standard) { Clips = [clip] }] }
        };
        var directory = Directory.CreateTempSubdirectory("nv-component-material-");
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, document);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            using var frozen = await VersionExport.FreezeAsync(file, true);
            await Check(4, new(102, 153, 255));
            await Check(12, new(51, 102, 0));
            await Check(8, new(204, 153, 255));

            async Task Check(int index, SKColor expected)
            {
                using var recording = await pipeline.RecordPreviewAsync(new(index, document.FrameRate), default, null);
                using var pixels = new SKBitmap(document.Width, document.Height);
                using var canvas = new SKCanvas(pixels);
                canvas.DrawPicture(recording);
                Assert.Equal(expected, pixels.GetPixel(16, 16));
                var target = ExportTarget.Frame(Path.Combine(directory.FullName, $"{index}.png"), index);
                await VideoExport.RunFrozenAsync(frozen, target, default, null, true, false, null, null, null, null);
                using var exported = SKBitmap.Decode(target.FullPath);
                Assert.Equal(pixels.Pixels, exported.Pixels);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task TrackWritesFollowComponentOrderAndRejectWrongTypesWithoutRetargetingDisabledSlots()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Light", """
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Light/Adjust")]
            public sealed class Light
            {
                [Input("gain", "Gain")]
                public double Gain { get; set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    inputs.Material.SetFloat("disabledOnly", 1);
                    var target = inputs.Materials[1];
                    if (frame.FrameIndex == 1)
                    {
                        target.SetFloat("rgb", Gain);
                    }
                    else
                    {
                        target.SetVector("rgb", Gain, 0, 1 - Gain);
                    }
                }
            }
            """, []) { Path = "Assets/Light.cs" };
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "RGB", """
            float3 rgb;
            float4 PSMain() : SV_Target { return float4(rgb, 1); }
            """, []) { Path = "Assets/RGB.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id);
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Role = EffectRole.MaterialEffect, Material = new(material.Id)
        };
        ScriptComponent Light(double gain) => new(Guid.NewGuid(), script.Id) { Parameters = new() { ["gain"] = gain } };
        var track = new Track(Guid.NewGuid(), "Lights", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 1) { Shape = new() }],
            Components = [Light(0), Light(1)],
            Effects = [effect with { Id = Guid.NewGuid(), Enabled = false }, effect]
        };
        var document = new ProjectDocument("Lights", 16, 16, new(30))
        {
            Scripts = [script, shader], Sequence = new() { Tracks = [track] },
            Resources = [new(material.Id, "Assets/RGB.nvmat", JsonSerializer.Serialize(material))]
        };
        var directory = Directory.CreateTempSubdirectory("nv-material-order-");
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, document);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            Assert.Equal(SKColors.Red, Pixel(await pipeline.EvaluateAsync(new(0, document.FrameRate), default)));
            Assert.Equal(1, pipeline.ComponentRequestCount);
            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                pipeline.EvaluateAsync(new(1, document.FrameRate), default));
            Assert.Contains("rgb", error.Message);
            Assert.Equal(SKColors.Red, Pixel(await pipeline.EvaluateAsync(new(2, document.FrameRate), default)));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task ShaderGraphUsesOnlyBoundTexturesAndRestoresItsDefaultOnTheNextFrame()
    {
        var directory = Directory.CreateTempSubdirectory("nv-material-texture-");
        try
        {
            ProjectAsset Image(string name, SKColor color)
            {
                var path = Path.Combine(directory.FullName, name + ".png");
                using var bitmap = new SKBitmap(2, 2);
                bitmap.Erase(color);
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(path, data.ToArray());
                return new(Guid.NewGuid(), AssetKind.Image, path);
            }
            var red = Image("Default", SKColors.Red);
            var green = Image("Bound", SKColors.Lime);
            var graph = ShaderGraphs.Create("Pattern");
            var input = ShaderGraphs.Property("Pattern", "Texture2D", 10, 20) with
            {
                AssetId = red.Id, Settings = new() { ["Name"] = "pattern" }
            };
            var previous = graph.Graph.Nodes.Single(n => n.Kind == "ShaderTexture");
            graph = graph with
            {
                Graph = new(graph.Graph.Nodes.Select(n => n == previous ? input : n).ToArray(),
                    graph.Graph.Connections.Select(edge => edge.From == previous.Id
                        ? edge with { From = input.Id, Output = "value" } : edge).ToArray())
            };
            var script = new ScriptAsset(Guid.NewGuid(), "Code", "Swap", """
                using System;
                using NanoVideo.Core.Frames;
                using NanoVideo.Core.Scripting;
                using NanoVideo.Scripting;

                [AddComponentMenu("Light/Swap")]
                public sealed class Swap
                {
                    [Input("art", "Art", ObjectKind = ComponentObjectKind.Texture)]
                    public Guid Art { get; set; }

                    public void Evaluate(FrameContext frame, ComponentInputs inputs)
                    {
                        if (frame.FrameIndex != 1)
                        {
                            inputs.Material.SetTexture("pattern", frame.FrameIndex == 0 ? Art : inputs.InstanceId);
                        }
                    }
                }
                """, []) { Path = "Assets/Swap.cs" };
            var clip = new Clip(Guid.NewGuid(), "Source", ClipKind.Shape, 0, 1)
            {
                Shape = new(),
                Components = [new(Guid.NewGuid(), script.Id) { Objects = new() { ["art"] = green.Id } }],
                Effects = [new(Guid.NewGuid(), graph.Id) { Role = EffectRole.ShaderGraph }]
            };
            var document = new ProjectDocument("Patterns", 16, 16, new(30))
            {
                Assets = [red, green], Scripts = [script], Graphs = [graph],
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
            };
            var file = FixtureMedia.Create(directory.FullName, document);
            using var frozen = await VersionExport.FreezeAsync(file, true);
            using var pipeline = await FramePipeline.LoadAsync(frozen.File, default, true);
            Assert.Equal(SKColors.Lime, Pixel(await pipeline.EvaluateAsync(new(0, document.FrameRate), default)));
            Assert.Equal(SKColors.Red, Pixel(await pipeline.EvaluateAsync(new(1, document.FrameRate), default)));
            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                pipeline.EvaluateAsync(new(2, document.FrameRate), default));
            Assert.Contains("pattern", error.Message);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static SKColor Pixel(Action<SKCanvas> draw)
    {
        using var pixels = new SKBitmap(16, 16);
        using var canvas = new SKCanvas(pixels);
        draw(canvas);
        return pixels.GetPixel(8, 8);
    }
}
