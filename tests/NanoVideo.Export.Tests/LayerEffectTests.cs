using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Media;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class LayerEffectTests
{
    [Fact]
    public async Task ExtractingTheProgrammableLightsPreservesPixelsTimingAndOnlyOneCopyOfEachStage()
    {
        var directory = Directory.CreateTempSubdirectory("nv-layer-effect-");
        try
        {
            var file = await NightVoyage.CreateAsync(directory.FullName, includeCode: true);
            var original = file.Document;
            var stars = original.Sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Components.Length > 0);
            var graph = EffectGraphs.Create(GraphKind.Filter, "Reusable") with { Path = "Assets/Reusable.nvgraph" };
            var steps = LayerEffectSelection.From(stars);
            var plan = LayerEffectBuilder.Extract(original, stars.Id, graph, steps);
            var definition = plan.Asset.Definition!;
            Assert.Equal(2, definition.Effects.Length);
            Assert.Single(definition.Components);
            Assert.Single(definition.Drivers);
            Assert.Empty(definition.Curves);
            var gain = definition.Ports.Single(item => item.Target.Property == "gain");
            Assert.Equal(.38, plan.Asset.Graph.Nodes.Single(node => node.Id == gain.Id).Ports[0].DefaultValue!.Value, 6);
            var music = definition.Ports.Single(item => item.Kind == LayerEffectPortKind.Music);
            Assert.Equal(Assert.Single(original.Sequence.Controllers).Id, plan.Instance.Bindings[music.Id.ToString("N")]);
            var savedOnly = plan.Apply(false);
            Assert.Same(original.Sequence, savedOnly.Sequence);
            var linked = plan.Apply(true);
            var host = linked.Sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Id == stars.Id);
            Assert.Same(stars.Curves, host.Curves);
            Assert.Equal(stars.AssetId, host.AssetId);
            Assert.Empty(host.Components);
            Assert.Empty(host.Drivers);
            Assert.Equal(plan.Instance, Assert.Single(host.Effects));
            var expanded = LayerEffectRuntime.Expand(linked);
            var runtime = expanded.Sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Id == stars.Id);
            Assert.Single(runtime.Components);
            var driver = Assert.Single(runtime.Drivers["Opacity"]);
            Assert.Equal(runtime.Components[0].Id, driver.ControllerId);
            Assert.Equal(DriverOperation.Multiply, driver.Operation);
            Assert.Equal(stars.Effects.Select(item => item.GraphId), runtime.Effects.Skip(1).Select(item => item.GraphId));
            using var prior = await FramePipeline.LoadAsync(file, default, true);
            var baselineExports = await ExportSamples(file, "before");
            ProjectStore.Save(file with { Document = linked });
            var reopened = ProjectStore.Open(file.Path);
            Assert.NotNull(reopened.Document.Graphs.Single(item => item.Id == graph.Id).Definition);
            using var result = await FramePipeline.LoadAsync(reopened, default, true);
            foreach (var index in new[] { 0, 30, 45, 90, 239, 240, 719 })
            {
                var expected = await Frame(prior, index);
                var actual = await Frame(result, index);
                Assert.True(expected.AsSpan().SequenceEqual(actual), $"Mismatch at frame {index}");
            }
            var attached = reopened.Document;
            var edited = EffectInputs.SetNumber(attached, plan.Instance.Id, gain.Id, .05);
            Assert.True(result.TryUpdateVisuals(edited));
            var baseline = await Frame(prior, 30);
            var dimmed = await Frame(result, 30);
            Assert.False(baseline.AsSpan().SequenceEqual(dimmed));
            Assert.True(result.TryUpdateVisuals(attached));
            var restored = await Frame(result, 30);
            Assert.True(baseline.AsSpan().SequenceEqual(restored));

            var afterExports = await ExportSamples(reopened, "after");
            Assert.Equal(baselineExports, afterExports);

            async Task<string[]> ExportSamples(ProjectFile source, string name)
            {
                var samples = new List<string>();
                foreach (var (first, end) in new[] { (0, 6), (44, 47), (239, 242), (717, 720) })
                {
                    var offline = source with { Document = source.Document with
                    {
                        Range = new(first / 30d, end / 30d), Export = new(EncodeMode: HardwareMode.Cpu)
                    } };
                    var output = Path.Combine(directory.FullName, $"{name}-{first}.mp4");
                    await VideoExport.RunAsync(offline, output, default, trusted: true);
                    using var probe = await ExportTools.ProbeAsync(output);
                    var video = probe.RootElement.GetProperty("streams").EnumerateArray()
                        .Single(stream => stream.GetProperty("codec_type").GetString() == "video");
                    Assert.Equal(end - first, int.Parse(video.GetProperty("nb_frames").GetString()!));
                    samples.Add(await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output, "-map", "0:v:0",
                        "-map", "0:a:0", "-f", "framecrc", "-"));
                }
                return [.. samples];
            }

            async Task<byte[]> Frame(FramePipeline pipeline, long frame)
            {
                var draw = await pipeline.EvaluateAsync(new(frame, original.FrameRate), default);
                using var bitmap = new SKBitmap(original.Width, original.Height);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.Bytes;
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void MultiplyIsAppliedOnceAndExistingTargetStepsRemainInOrder()
    {
        var multiply = new PropertyDriver(Guid.NewGuid(), DriverOperation.Multiply) { Value = new(.5) };
        var source = new Clip(Guid.NewGuid(), "Source", ClipKind.Shape, 0, 4)
        {
            Shape = new(), Transform = new() { Opacity = .6 }, Drivers = new() { ["Opacity"] = [multiply] }
        };
        var graph = EffectGraphs.Create(GraphKind.Filter, "Scale");
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [source] }]
        };
        var project = ProjectDocument.CreateDefault("Example") with { Sequence = sequence };
        var selected = LayerEffectSelection.From(source);
        var plan = LayerEffectBuilder.Extract(project, source.Id, graph, selected);
        var linked = plan.Apply(true);
        var runtime = LayerEffectRuntime.Expand(linked);
        Assert.Equal(.3, new PropertyFrame(runtime.Sequence, 0).Transform(source.Id).Opacity, 6);
        Assert.Single(runtime.Sequence.Tracks[0].Clips[0].Drivers["Opacity"]);
        Assert.Empty(linked.Sequence.Tracks[0].Clips[0].Drivers);
    }
}
