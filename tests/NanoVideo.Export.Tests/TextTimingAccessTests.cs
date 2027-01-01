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

public sealed class TextTimingAccessTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-cue-api-");
    private const int FPS = 24;
    private const int WIDTH = 192;

    private static Clip Letters() => new(Guid.NewGuid(), "Letters", ClipKind.Text, 0, 2)
    {
        Text = new("OO")
        {
            Timing = [new(0, 1, 0, 1), new(1, 1, 1.25, 2)], FontSize = 40, Color = 0xFFFFFFFF,
            CueMotions = [[new(nameof(GlyphTransform.Opacity), [new(0, 1)])]]
        }
    };

    private static ProjectDocument Document(Clip clip) => new("Timing", WIDTH, 96, new(FPS))
    {
        Sequence = new() { Tracks = [new(Guid.NewGuid(), "Letters", TrackKind.Standard) { Clips = [clip] }] }
    };

    [Fact]
    public async Task WorkerReadsOwnAndBoundClocksOnHistoricalTicksAndBackwardsSeeks()
    {
        const string SOURCE = """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Timing/Probe")]
            [SimulationRate(4)]
            public sealed class Probe : IStatefulComponent
            {
                [Input("track", "Track", ObjectKind = ComponentObjectKind.TextTrack)]
                public Guid Track { get; set; }

                [Input("clip", "Clip", ObjectKind = ComponentObjectKind.TextClip)]
                public Guid Clip { get; set; }

                [Input("missing", "Missing", ObjectKind = ComponentObjectKind.TextClip)]
                public Guid Missing { get; set; }

                [Output("sum", "Sum")]
                public double Sum { get; private set; }

                private double accumulated;

                public void Initialize(FrameContext frame, ComponentInputs inputs) => accumulated = 0;

                public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds)
                {
                    var timing = inputs.GetTextTiming("clip");
                    if (timing == null || timing.ClipId != Clip || inputs.GetTextTimings("track").Length != 1 ||
                        frame.Text == null || timing.Time != frame.Text.Time || inputs.GetTextTiming("missing") != null)
                    {
                        throw new InvalidOperationException("Wrong text source");
                    }
                    accumulated += timing.Time;
                }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    Sum = accumulated + inputs.GetTextTiming("track").Sample(1).Value.Progress;
                }
                public byte[] CaptureState() => BitConverter.GetBytes(accumulated);
                public void RestoreState(ReadOnlySpan<byte> state) => accumulated = BitConverter.ToDouble(state);
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Probe", SOURCE, []) { Path = "Assets/Probe.cs" };
        var clip = Letters();
        var track = Guid.NewGuid();
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Objects = new() { ["clip"] = clip.Id, ["track"] = track, ["missing"] = track }
        };
        var doc = Document(clip with { Components = [component] });
        doc = doc with { Scripts = [script], Sequence = new() { Tracks = [doc.Sequence.Tracks[0] with { Id = track }] } };
        var file = ProjectCreationService.Create(root.FullName, doc);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        List<ScriptLog> logs = [];
        pipeline.ScriptLogged += logs.Add;
        foreach (var frame in new[] { 36, 12, 24, 36 })
        {
            await pipeline.EvaluateAsync(new(frame, new(FPS)), default);
            var values = Assert.IsType<ComponentFrame>(pipeline.PropertyInputs(file.Document).Latest);
            var count = frame / 6;
            var expected = count * (count + 1) / 8d + Math.Max(0, (frame / 24d - 1.25) / .75);
            Assert.Equal(expected, values.Read(component.Id, "sum")!.Value.Scalar, 6);
        }
        Assert.Single(logs, log => log.Level == "Warning" && log.ComponentId == component.Id);
    }

    [Fact]
    public async Task TransitionKeepsBothTrackSamplesAndSwitchesThePrimaryWithThePicture()
    {
        const string SOURCE = """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Timing/TransitionProbe")]
            public sealed class TransitionProbe
            {
                [Input("track", "Track", ObjectKind = ComponentObjectKind.TextTrack)]
                public Guid Track { get; set; }

                [Output("value", "Value")]
                public double Value { get; private set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    var all = inputs.GetTextTimings("track");
                    Value = all.Length * 10 + inputs.GetTextTiming("track").Time;
                }
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "TransitionProbe", SOURCE, []) { Path = "Assets/TransitionProbe.cs" };
        var outgoing = Letters();
        var incoming = Letters() with { Start = 1 };
        var id = Guid.NewGuid();
        var component = new ScriptComponent(Guid.NewGuid(), script.Id) { Objects = new() { ["track"] = id } };
        var track = new Track(id, "Clock", TrackKind.Standard)
        {
            Clips = [outgoing, incoming], Components = [component],
            Transitions = [new(Guid.NewGuid(), outgoing.Id, incoming.Id, 1, new(Guid.NewGuid(), TransitionPresets.All[0].Id))]
        };
        var doc = Document(outgoing) with { Scripts = [script], Sequence = new() { Tracks = [track] } };
        var file = ProjectCreationService.Create(root.FullName, doc);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        foreach (var (frame, expected) in new[] { (12, 10.5), (30, 21.25), (36, 20.5), (48, 11d) })
        {
            await pipeline.EvaluateAsync(new(frame, new(FPS)), default);
            var values = Assert.IsType<ComponentFrame>(pipeline.PropertyInputs(file.Document).Latest);
            Assert.Equal(expected, values.Read(component.Id, "value")!.Value.Scalar, 6);
        }
    }

    [Fact]
    public async Task BuiltinHeaderAndTwoPassMapStayAlignedInPreviewAndFrozenExport()
    {
        const string SOURCE = """
            #include <NanoVideo/TextTiming.hlsli>
            float4 PSMain(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
            {
                float2 cue = nv_textCueAt(uv);
                float4 range = nv_textCueRange(cue.x);
                float4 state = nv_textCueState(cue.x);
                return float4(state.y, range.z, nv_cueProgress, 1) * cue.y;
            }
            """;
        Assert.Empty(ShaderIncludes.Paths("Assets/Mask.hlsl", SOURCE));
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Mask", SOURCE, []) { Path = "Assets/Mask.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id)
        {
            Passes = [new(shader.Id) { Scale = .5 }, new(shader.Id)]
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(material.Id), Role = EffectRole.MaterialEffect
        };
        var document = Document(Letters() with { Effects = [effect], Transform = new() { X = 16 } }) with
        {
            Scripts = [shader], Resources = [new(material.Id, "Assets/Mask.nvmat", JsonSerializer.Serialize(material))]
        };
        var file = ProjectCreationService.Create(root.FullName, document);
        using var renderer = await FramePipeline.LoadAsync(file, default, true);
        var pixels = await Draw(renderer, 12);
        Assert.Contains(pixels, p => p.Red is > 100 and < 150 && p.Green == 0 && p.Blue > 100);
        Assert.Contains(pixels, p => p.Red == 0 && p.Green > 240 && p.Blue > 100);
        Assert.DoesNotContain(pixels.Where((_, i) => i % WIDTH < WIDTH / 2 + 16), p => p.Green > 240);
        using var frozen = await VersionExport.FreezeAsync(file, true);
        var target = ExportTarget.Frame(Path.Combine(root.FullName, "Map.png"), 12);
        await VideoExport.RunFrozenAsync(frozen, target, default, null, true, false, null, null, null, null);
        using var png = SKBitmap.Decode(target.FullPath);
        Assert.Equal(pixels, png.Pixels);
    }

    [Fact]
    public async Task ExplicitTrackTimingDrivesShaderGraphWithoutImplicitSpatialData()
    {
        var letters = Letters();
        var track = new Track(Guid.NewGuid(), "Clock", TrackKind.Standard) { Clips = [letters], Visible = false };
        var timing = NodeCatalog.Create("ShaderTextTiming", 0, 0);
        var map = NodeCatalog.Create("ShaderTextCueMap", 0, 0);
        var color = NodeCatalog.Create("ShaderVector4", 0, 0);
        var output = NodeCatalog.Create("ShaderPixel", 0, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Clock", new([timing, map, color, output],
        [
            new(timing.Id, "progress", color.Id, "x"), new(timing.Id, "active", color.Id, "y"),
            new(map.Id, "coverage", color.Id, "z"), new(color.Id, "value", output.Id, "color")
        ])) { Kind = GraphKind.Shader };
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Role = EffectRole.ShaderGraph, Bindings = new() { ["TextTiming"] = track.Id }
        };
        var background = new Clip(Guid.NewGuid(), "Solid", ClipKind.Shape, 0, 2) { Shape = new(), Effects = [effect] };
        var doc = Document(background);
        doc = doc with { Graphs = [graph], Sequence = new() { Tracks = [.. doc.Sequence.Tracks, track] } };
        var file = ProjectCreationService.Create(root.FullName, doc);
        using var renderer = await FramePipeline.LoadAsync(file, default);
        Assert.All(await Draw(renderer, 12), p => Assert.True(p.Red is 127 or 128 && p.Green == 255 && p.Blue == 0));
        Assert.All(await Draw(renderer, 24), p => Assert.Equal(SKColors.Black, p));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task ExternalPictureMaskHonorsSelectedIndexClipMaskAndTrackTransform(int index, bool visible)
    {
        var letters = Letters() with
        {
            Mask = new() { OffsetX = 24, Width = 48, Height = 96 }, Transform = new() { X = 10 }
        };
        var track = new Track(Guid.NewGuid(), "Text", TrackKind.Standard)
        {
            Clips = [letters], Transform = new() { X = 20 }
        };
        var filter = EffectGraphs.Create(GraphKind.Filter, "External mask");
        var background = filter.Graph.Nodes[0];
        var output = filter.Graph.Nodes[1];
        var image = NodeCatalog.Create("Image", 0, 0);
        var cue = NodeInputs.WithValue(NodeCatalog.Create("TextCueMap", 0, 0), "cue", index.ToString());
        var mask = NodeCatalog.Create("Mask", 0, 0);
        var blend = NodeCatalog.Create("Blend", 0, 0);
        filter = filter with
        {
            Graph = new([background, image, cue, mask, blend, output],
            [
                new(image.Id, "layer", mask.Id, "input"), new(cue.Id, "layer", mask.Id, "mask"),
                new(background.Id, "value", blend.Id, "bottom"), new(mask.Id, "layer", blend.Id, "top"),
                new(blend.Id, "layer", output.Id, "value")
            ])
        };
        var effect = new EffectInstance(Guid.NewGuid(), filter.Id)
        {
            Bindings = new() { ["TextTiming"] = letters.Id, [image.Id.ToString("N")] = track.Id }
        };
        var plate = new Clip(Guid.NewGuid(), "Plate", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFF000000 }, Effects = [effect]
        };
        var doc = Document(plate);
        doc = doc with { Graphs = [filter], Sequence = new() { Tracks = [.. doc.Sequence.Tracks, track] } };
        var file = ProjectCreationService.Create(root.FullName, doc);
        using var renderer = await FramePipeline.LoadAsync(file, default);
        var pixels = await Draw(renderer, 12);
        Assert.Equal(visible, pixels.Any(p => p.Red > 128));
        Assert.DoesNotContain(pixels.Where((_, i) => i % WIDTH < WIDTH / 2 + 30), p => p.Red > 128);
    }

    private static async Task<SKColor[]> Draw(FramePipeline renderer, int index)
    {
        var draw = await renderer.EvaluatePreviewAsync(new(index, new(FPS)), default, new());
        using var pixels = new SKBitmap(renderer.Size.Width, renderer.Size.Height);
        using var canvas = new SKCanvas(pixels);
        draw(canvas);
        return pixels.Pixels;
    }

    public void Dispose() => root.Delete(true);
}
