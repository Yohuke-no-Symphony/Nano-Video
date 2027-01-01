using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class VfxPipelineTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-vfx-");

    [Fact]
    public async Task ExactScrubAndExportUseTheSameSimulationTimeAndDoNotInheritTheSimplifiedDraw()
    {
        var file = Document(VfxPresets.All[2]);
        using var full = await FramePipeline.LoadAsync(file, default);
        Assert.False(full.SupportsConcurrentFrames);
        await Draw(full, 0);
        await Draw(full, 30);
        var expected = await Draw(full, 300);
        var simplified = await Draw(full, 300, true);
        Assert.NotEqual(expected, simplified);
        await Draw(full, 42);
        Assert.Equal(expected, await Draw(full, 300));
        using var selected = await FramePipeline.LoadAsync(file with
        {
            Document = file.Document with { Range = new(10, 11) }
        }, default);
        Assert.Equal(expected, await Draw(selected, 0));
        using var restarted = await FramePipeline.LoadAsync(file with
        {
            Document = file.Document with { Range = new(10, 11, true) }
        }, default);
        Assert.Equal(await Draw(full, 0), await Draw(restarted, 0));
        Assert.NotEqual(expected, await Draw(restarted, 0));
    }

    [Fact]
    public async Task PausingAfterSimplifiedPlaybackAndRandomSeekingMatchesAnIndependentPngExport()
    {
        var source = Document(VfxPresets.All[0]);
        var track = source.Document.Sequence.Tracks[0];
        var graph = VfxPresets.All[2];
        var rate = Subgraphs.Ports(graph).Single(p => VfxPresets.PortId(graph, p) == "VfxRate");
        var motion = new AnimationCurve("Position", [new(0, new Vector2(-10, 2)), new(5, new Vector2(10, -4))]);
        var title = track.Clips[0] with
        {
            Kind = ClipKind.Text,
            Text = new("Flow") { FontSize = 24 },
            Duration = 5.5,
            Curves = [motion],
            Effects = VfxPresets.All.Select(preset => new EffectInstance(Guid.NewGuid(), preset.Id)
            {
                Role = EffectRole.VisualEffect, Local = true,
                Curves = preset == graph ? [new(rate.Id, [new(0, 40), new(2.75, 125), new(5.5, 48)])] : []
            }).ToArray()
        };
        var file = ProjectCreationService.Create(directory.FullName, source.Document with
        {
            Sequence = new() { Tracks = [track with { Clips = [title] }] }
        });
        using var preview = await FramePipeline.LoadAsync(file, default);
        for (var i = 0; i < 150; i++)
        {
            await Draw(preview, 7 + i, true);
        }
        for (var i = 0; i < 37; i++)
        {
            await Draw(preview, (int)((17 * i % 37 + .5) / 37 * 165), true);
        }
        var simplified = await Draw(preview, 82, true);
        var paused = await Draw(preview, 82);
        Assert.NotEqual(simplified, paused);
        using var cold = await FramePipeline.LoadAsync(file, default);
        Assert.Equal(paused, await Draw(cold, 82));
        using var frozen = await VersionExport.FreezeAsync(file, false);
        var target = ExportTarget.Frame(Path.Combine(directory.FullName, "paused.png"), 82);
        await VideoExport.RunFrozenAsync(frozen, target, default, null, false, false, null, null, null, null);
        using var png = SKBitmap.Decode(target.FullPath);
        Assert.Equal(png.Pixels, paused);
    }

    [Theory]
    [InlineData("VfxMarker")]
    [InlineData("VfxNote")]
    public async Task MaskedBurstsUseBoundTimelineEventsAndTrimmedMidiSourceTime(string triggerKind)
    {
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/mask.png");
        directory.CreateSubdirectory("Assets");
        using (var mask = new SKBitmap(8, 8))
        {
            mask.Erase(SKColors.Transparent);
            mask.SetPixel(1, 4, SKColors.White);
            using var encoded = mask.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(directory.FullName, image.Path), encoded.ToArray());
        }
        var midi = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/events.nvasset");
        await File.WriteAllTextAsync(Path.Combine(directory.FullName, midi.Path), """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":3,"TrackNames":["Notes"],"Notes":[{"Start":0.125,"End":0.3,"Track":0,"Pitch":60,"Velocity":0.708661417},{"Start":1,"End":1.35,"Track":0,"Pitch":64,"Velocity":0.708661417}],"BarCount":2}}""");
        var source = new Clip(Guid.NewGuid(), midi.Name, ClipKind.Midi, .25, 1)
        {
            SourceIn = .5, Speed = 2, SourceDuration = 3, AssetId = midi.Id
        };
        var marker = new TimelineMarker(Guid.NewGuid(), "Trigger", .5, MarkerKind.Point);
        var graph = VfxGraphs.Create("Masked");
        var trigger = NodeCatalog.Create(triggerKind, 0, 0);
        var notes = NodeCatalog.Create("Midi", 0, 0);
        var input = Subgraphs.Port(true, "Mask", "Layer", 0, 0);
        var point = graph.Graph.Nodes.Single(n => n.Kind == "VfxPoint");
        var emit = graph.Graph.Nodes.Single(n => n.Kind == "VfxEmit");
        var nodes = graph.Graph.Nodes.Select(n => n.Kind switch
        {
            "VfxPoint" => NodeCatalog.Create("VfxImageMask", 0, 0) with { Id = point.Id },
            "VfxEmit" => NodeInputs.WithValue(NodeInputs.WithValue(NodeInputs.WithValue(n, "burst", "0"),
                "rate", "0"), "perEvent", "20"),
            "VfxInitialize" => NodeInputs.WithValue(n, "radius", ".02"),
            _ => n
        });
        List<Connection> edges = [.. graph.Graph.Connections, new(input.Id, "value", point.Id, "mask"),
            new(trigger.Id, "events", emit.Id, "events")];
        if (triggerKind == "VfxNote")
        {
            edges.Add(new(notes.Id, "notes", trigger.Id, "notes"));
        }
        graph = graph with { Graph = new([.. nodes, trigger, notes, input], [.. edges]) };
        var file = Document(graph, effect => effect.Bind(input.Id.ToString("N"), image.Id)
            .Bind((triggerKind == "VfxNote" ? notes : trigger).Id.ToString("N"),
                triggerKind == "VfxNote" ? source.Id : marker.Id));
        var original = file.Document.Sequence;
        file = file with { Document = file.Document with
        {
            Graphs = [graph], Assets = [image, midi],
            Sequence = original with
            {
                Tracks = [.. original.Tracks, new(Guid.NewGuid(), "Notes", TrackKind.Standard) { Clips = [source] }],
                Markers = [marker, new(Guid.NewGuid(), "Other", .3, MarkerKind.Point)]
            }
        } };
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        var hit = await Draw(pipeline, 15);
        var before = await Draw(pipeline, 14);
        Assert.Single(before.Distinct());
        Assert.NotEqual(before, hit);
        Assert.DoesNotContain(hit.Where((_, index) => index % 200 > 75), color => color.Red > 20);
        Assert.Equal(hit, await Draw(pipeline, 15));
        using var selected = await FramePipeline.LoadAsync(file with
        {
            Document = file.Document with { Range = new(.5, 1) }
        }, default);
        Assert.Equal(hit, await Draw(selected, 0));
    }

    [Fact]
    public async Task DisablingAMaskRestoresBothThePictureAndItsParticleEmissionArea()
    {
        var graph = VfxGraphs.Create("Mask");
        graph = graph with { Graph = graph.Graph with
        {
            Nodes = graph.Graph.Nodes.Select(node => node.Kind switch
            {
                "VfxPoint" => NodeCatalog.Create("VfxImageMask", 0, 0) with { Id = node.Id },
                "VfxEmit" => NodeInputs.WithValue(node, "burst", "100"),
                "VfxInitialize" => NodeInputs.WithValue(node, "radius", ".02"),
                _ => node
            }).ToArray()
        } };
        var file = Document(graph);
        var track = file.Document.Sequence.Tracks[0];
        var shape = track.Clips[0].WithContent(new ShapeContent { Shape = new() { Fill = 0xFF0000FF } }) with
        {
            Curves = [new("MaskOffset", [new(0, new Vector2(-60, 0)), new(1, new Vector2(60, 0))])]
        };
        var mask = new LayerMask { Width = 40, Height = 80, Feather = 2 };
        var document = file.Document with { Graphs = [graph] };
        ProjectDocument WithMask(LayerMask? value) => document with
        {
            Sequence = new() { Tracks = [track with { Clips = [shape with { Mask = value }] }] }
        };
        using var pipeline = await FramePipeline.LoadAsync(file with { Document = WithMask(mask) }, default);
        var masked = await Draw(pipeline, 0);
        Assert.Contains(masked, color => color.Red > 50);
        Assert.DoesNotContain(masked.Where((_, index) => index % 200 > 120), color => color.Red > 50 || color.Blue > 50);
        Assert.True(pipeline.TryUpdateVisuals(WithMask(mask with { Disabled = true })));
        var disabled = await Draw(pipeline, 0);
        var right = disabled.Where((_, index) => index % 200 > 120);
        Assert.Contains(right, color => color == SKColors.Blue);
        Assert.Contains(right, color => color.Red > 50);
        Assert.True(pipeline.TryUpdateVisuals(WithMask(null)));
        Assert.Equal(disabled, await Draw(pipeline, 0));
        Assert.True(pipeline.TryUpdateVisuals(WithMask(mask)));
        Assert.Equal(masked, await Draw(pipeline, 0));
    }

    [Fact]
    public async Task ATextEmitterUsesTheLayoutAndTransformAtBirthEvenOnAColdSeek()
    {
        var graph = VfxGraphs.Create("Outline");
        graph = graph with { Graph = graph.Graph with
        {
            Nodes = graph.Graph.Nodes.Select(n => n.Kind switch
            {
                "VfxPoint" => NodeCatalog.Create("VfxTextOutline", 0, 0) with { Id = n.Id },
                "VfxEmit" => NodeInputs.WithValue(NodeInputs.WithValue(n, "burst", "100"), "rate", "0"),
                "VfxInitialize" => NodeInputs.WithValue(NodeInputs.WithVector(
                    NodeInputs.WithVector(n, "velocity", default), "velocitySpread", default), "radius", ".015"),
                _ => n
            }).ToArray()
        } };
        var file = Document(graph);
        var track = file.Document.Sequence.Tracks[0];
        var clip = track.Clips[0] with
        {
            Kind = ClipKind.Text,
            Text = new("X") { FontSize = 40 },
            Curves = [new("Position", [new(0, new Vector2(-50, 0)), new(1, new Vector2(50, 0))])]
        };
        file = file with { Document = file.Document with
        {
            Graphs = [graph],
            Sequence = new() { Tracks = [track with { Clips = [clip] }] }
        } };
        using var sequential = await FramePipeline.LoadAsync(file, default);
        await Draw(sequential, 0);
        var expected = await Draw(sequential, 30);
        Assert.Contains(expected.Where((_, index) => index % 200 < 100), color => color.Red > 50);
        using var direct = await FramePipeline.LoadAsync(file, default);
        Assert.Equal(expected, await Draw(direct, 30));
    }

    [Fact]
    public async Task SharedPrecompositionInstancesUseIndependentSourceTimesAndRewind()
    {
        var file = Document(VfxPresets.All[0]);
        var child = new TimelineDocument(Guid.NewGuid(), "Snow", "", 200, 120, new(30))
        {
            Sequence = file.Document.Sequence
        };
        var a = new Clip(Guid.NewGuid(), child.Name, ClipKind.Composition, 0, 1) { CompositionId = child.Id };
        var b = a with { Id = Guid.NewGuid(), Start = 1, SourceIn = 1.5 };
        var main = new TimelineDocument(Guid.NewGuid(), "Main", "", 200, 120, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Parent", TrackKind.Standard) { Clips = [a, b] }] }
        };
        var parent = file.Document with
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, child], Sequence = main.Sequence
        };
        async Task<SKColor[]> SingleInstance(Clip clip)
        {
            var single = main with { Sequence = new()
            {
                Tracks = [main.Sequence.Tracks[0] with { Clips = [clip with { Start = 0 }] }]
            } };
            using var pipeline = await FramePipeline.LoadAsync(file with { Document = parent with
            {
                Sequence = single.Sequence, Timelines = [single, child]
            } }, default);
            return await Draw(pipeline, 15);
        }

        using var nested = await FramePipeline.LoadAsync(file with { Document = parent }, default);
        var first = await SingleInstance(a);
        var second = await SingleInstance(b);
        Assert.NotEqual(first, second);
        Assert.Equal(first, await Draw(nested, 15));
        Assert.Equal(second, await Draw(nested, 45));
        Assert.Equal(first, await Draw(nested, 15));
    }

    [Fact]
    public async Task ATrimmedOrSplitEffectRecoversItsPreRollAndCurves()
    {
        var graph = VfxPresets.All[0];
        var rate = Subgraphs.Ports(graph).Single(p => VfxPresets.PortId(graph, p) == "VfxRate");
        var file = Document(graph, effect => effect with
        {
            Start = .5,
            Curves = [new(rate.Id, [new(0, 16), new(4, 80)])]
        });
        var sequence = file.Document.Sequence;
        var id = sequence.Tracks[0].Clips[0].Id;
        var trimmed = TimelineEdit.Resize(sequence, id, 2, 10);
        var split = TimelineEdit.Split(sequence, id, 2);
        var restored = TimelineEdit.Resize(trimmed, id, 0, 12);
        using var original = await FramePipeline.LoadAsync(file, default);
        var expected = await Draw(original, 93);
        foreach (var edited in new[] { trimmed, split, restored })
        {
            var clip = edited.Tracks[0].Clips.Last();
            var effect = Assert.Single(clip.Effects);
            Assert.Equal(edited == restored ? 0 : 1.5, effect.SimulationOffset.TotalSeconds);
            using var renderer = await FramePipeline.LoadAsync(file with { Document = file.Document with { Sequence = edited } }, default);
            Assert.Equal(expected, await Draw(renderer, 93));
        }
    }

    [Fact]
    public async Task VisualEditsInvalidateTheSimulationAndAlreadyPublishedFramesStayImmutable()
    {
        var graph = VfxPresets.All[1];
        var seed = Subgraphs.Ports(graph).Single(p => VfxPresets.PortId(graph, p) == "VfxSeed");
        var file = Document(graph);
        var original = file.Document;
        var track = original.Sequence.Tracks[0];
        var clip = track.Clips[0];
        var updated = clip with { Effects = [clip.Effects[0] with { Parameters = new() { [seed.Id] = 569 } }] };
        var edited = original with { Sequence = original.Sequence with { Tracks = [track with { Clips = [updated] }] } };
        using var renderer = await FramePipeline.LoadAsync(file, default);
        var published = await renderer.EvaluateAsync(new(90, original.FrameRate), default);
        var before = Draw(renderer, published);
        Assert.True(renderer.TryUpdateVisuals(edited));
        var after = await Draw(renderer, 90);
        Assert.NotEqual(before, after);
        Assert.Equal(before, Draw(renderer, published));
        using var reference = await FramePipeline.LoadAsync(file with { Document = edited }, default);
        Assert.Equal(await Draw(reference, 90), after);
    }

    [Fact]
    public async Task GraphAndMaterialAreBothActiveAndTheParticleLayerKeepsTheOriginalPicture()
    {
        var graph = VfxGraphs.Create("Point");
        graph = graph with { Graph = graph.Graph with
        {
            Nodes = graph.Graph.Nodes.Select(n => n.Kind == "VfxInitialize"
                ? NodeInputs.WithValue(n, "radius", ".12") : n).ToArray()
        } };
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Tint", """
            Texture2D<float4> inputLayer;
            float4 PSMain(float4 pos : SV_Position) : SV_Target
            {
                return float4(0, 1, 0, 1) * inputLayer.Load(int3(pos.xy, 0)).a;
            }
            """, []) { Path = "Assets/Tint.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id);
        var file = Document(graph, e => e with { Material = new(material.Id) });
        var track = file.Document.Sequence.Tracks[0];
        var shape = track.Clips[0].WithContent(new ShapeContent { Shape = new() { Fill = 0xFF0000FF } });
        var document = file.Document with
        {
            Sequence = new() { Tracks = [track with { Clips = [shape] }] },
            Graphs = [graph], Scripts = [shader],
            Resources = [new(material.Id, "Assets/Tint.nvmat", JsonSerializer.Serialize(material))]
        };
        using var renderer = await FramePipeline.LoadAsync(file with { Document = document }, default, true);
        var result = await Draw(renderer, 0);
        Assert.Equal(SKColors.Lime, result[60 * 200 + 100]);
        Assert.Equal(SKColors.Blue, result[60 * 200 + 55]);
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(24000, 1001)]
    public async Task ScriptDrivenParticleEventsMatchNativeMarkerCountsAcrossSubsteps(int numerator, int denominator)
    {
        var graph = VfxGraphs.Create("Burst");
        var cue = NodeCatalog.Create("VfxMarker", 0, 0);
        var signal = NodeCatalog.Create("OnMarker", 0, 0);
        var output = Subgraphs.Port(false, "Hits", "Number", 0, 0);
        var script = new GraphAsset(Guid.NewGuid(), "Cues", new([signal, output],
            [new(signal.Id, "value", output.Id, "value")])) { Kind = GraphKind.Script };
        var input = Subgraphs.Port(true, "Events", "Number", 0, 0);
        var emit = graph.Graph.Nodes.Single(n => n.Kind == "VfxEmit");
        var scriptEffect = ComponentCatalog.Get(EffectRole.ScriptMachine).Create(Guid.NewGuid(), script.Id);
        var markers = new[] { 0, .164, .166, .2, .501, .999 }.Select(time =>
            new TimelineMarker(Guid.NewGuid(), "Point", time, MarkerKind.Point)).ToArray();
        var rate = new FrameRate(numerator, denominator);

        ProjectFile Build(bool driven)
        {
            var props = graph.Graph.Nodes.Select(n => n.Kind == "VfxEmit" ? n with
            {
                Settings = new() { ["burst"] = "0", ["rate"] = "0", ["perEvent"] = "12" }
            } : n);
            var link = driven ? new Connection(input.Id, "value", emit.Id, "events") :
                new Connection(cue.Id, "events", emit.Id, "events");
            var definition = graph with
            {
                Graph = new([.. props, driven ? input : cue], [.. graph.Graph.Connections, link])
            };
            var file = Document(definition, effect => !driven ? effect : effect with
            {
                Drivers = new()
                {
                    [input.Id.ToString("N")] = [new(Guid.NewGuid(), DriverOperation.Replace)
                    {
                        ControllerId = scriptEffect.Id, Output = output.Id.ToString("N")
                    }]
                }
            });
            var track = file.Document.Sequence.Tracks.Single();
            var clip = track.Clips.Single();
            clip = clip with { Effects = [scriptEffect, .. clip.Effects] };
            return file with { Document = file.Document with
            {
                FrameRate = rate, Graphs = [definition, script],
                Sequence = new() { Tracks = [track with { Clips = [clip] }], Markers = markers }
            } };
        }
        using var direct = await FramePipeline.LoadAsync(Build(false), default);
        using var scripted = await FramePipeline.LoadAsync(Build(true), default);
        foreach (var index in new[] { 0, 3, 4, 20, 30, 6, 20 })
        {
            var expected = Draw(direct, await direct.EvaluateAsync(new(index, rate), default));
            var actual = Draw(scripted, await scripted.EvaluateAsync(new(index, rate), default));
            Assert.True(expected.SequenceEqual(actual), $"Frame {index}, differing pixels {expected.Zip(actual).Count(pair => pair.First != pair.Second)}");
        }
    }

    [Fact]
    public async Task BuiltinAndProjectGraphReferencesArePinnedInFrozenSnapshots()
    {
        var preset = VfxPresets.All[0];
        var original = Document(preset);
        var copy = EffectGraphs.Copy(preset, "Snow");
        var second = new Clip(Guid.NewGuid(), "Second", ClipKind.Empty, 12, 1)
        {
            Effects = [new(Guid.NewGuid(), copy.Id) { Role = EffectRole.VisualEffect }]
        };
        var sequence = original.Document.Sequence;
        var file = ProjectCreationService.Create(directory.FullName, original.Document with
        {
            Graphs = [copy],
            Sequence = TimelineEdit.Insert(sequence, sequence.Tracks[0].Id, second)
        });
        using var frozen = await VersionExport.FreezeAsync(file, false);
        Assert.Contains(frozen.File.Document.Graphs, asset => asset.Id == preset.Id && asset.Kind == GraphKind.Vfx);
        Assert.Contains(frozen.File.Document.Graphs, asset => asset.Id == copy.Id && asset.Kind == GraphKind.Vfx);
        Assert.DoesNotContain(file.Document.Graphs, asset => asset.Id == preset.Id);
        using var renderer = await FramePipeline.LoadAsync(frozen.File, default);
        Assert.Equal(await Draw(renderer, 0), await Draw(renderer, 360));
        var versions = new ProjectVersions(file);
        var version = await versions.SaveAsync("pinned");
        using var snapshot = await versions.OpenAsync(version.Id);
        using var restored = await FramePipeline.LoadAsync(snapshot.File, default);
        Assert.Equal(await Draw(renderer, 15), await Draw(restored, 15));
    }

    private ProjectFile Document(GraphAsset asset, Func<EffectInstance, EffectInstance>? configure = null)
    {
        var effect = new EffectInstance(Guid.NewGuid(), asset.Id) { Role = EffectRole.VisualEffect };
        var clip = new Clip(Guid.NewGuid(), "Particles", ClipKind.Empty, 0, 12)
        {
            Effects = [configure?.Invoke(effect) ?? effect]
        };
        return new(Path.Combine(directory.FullName, "Vfx.nvproj"), new("Vfx", 200, 120, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "FX", TrackKind.Standard) { Clips = [clip] }] }
        });
    }

    private static async Task<SKColor[]> Draw(FramePipeline renderer, int index, bool simplified = false)
    {
        var draw = await renderer.EvaluatePreviewAsync(new(index, new(30)), default, new() { Simplified = simplified });
        return Draw(renderer, draw);
    }

    private static SKColor[] Draw(FramePipeline renderer, Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(renderer.Size.Width, renderer.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.Pixels;
    }

    public void Dispose() => directory.Delete(true);
}
