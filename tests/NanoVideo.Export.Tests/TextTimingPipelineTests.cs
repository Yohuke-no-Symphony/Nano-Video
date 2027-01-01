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

public sealed class TextTimingPipelineTests : IDisposable
{
    private const int WIDTH = 192;
    private const int FPS = 24;
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-text-timing-");

    [Fact]
    public async Task OutlineEmitsOnlyFromVisibleGlyphsAtTheirCueOffsets()
    {
        var file = CreateSource();
        using var renderer = await FramePipeline.LoadAsync(file, default);
        var before = await Draw(renderer, 5);
        Assert.DoesNotContain(before, Ink);
        var first = await Draw(renderer, 18);
        AssertGlyphAndParticles(first, left: true);
        Assert.DoesNotContain(first.Where((_, index) => index % WIDTH >= WIDTH / 2), Ink);
        var boundary = await Draw(renderer, 30);
        Assert.DoesNotContain(boundary.Where((_, index) => index % WIDTH >= WIDTH / 2), Ink);
        var both = await Draw(renderer, 42);
        AssertGlyphAndParticles(both, left: true);
        AssertGlyphAndParticles(both, left: false);
        Assert.Equal(first, await Draw(renderer, 18));
        Assert.Equal(before, await Draw(renderer, 5));
    }

    [Fact]
    public async Task TrimmedDoubleSpeedCompositionMatchesSourceTimeOnRandomSeeksAndFrozenWorker()
    {
        var source = CreateSource();
        var clip = new Clip(Guid.NewGuid(), "Inset", ClipKind.Composition, 0, 2.25)
        {
            CompositionId = source.Document.TimelineId, SourceDuration = 2.25
        };
        var track = new Track(Guid.NewGuid(), "Parent", TrackKind.Standard) { Clips = [clip] };
        var untrimmed = new TimelineSequence { Tracks = [track] };
        var trimmed = TimelineEdit.Resize(untrimmed, clip.Id, .25, 2);
        var parent = TimelineFiles.Create(source.Document, "Double speed") with
        {
            Sequence = TimelineEdit.Resize(trimmed, clip.Id, .25, 1, stretch: true)
        };
        var saved = ProjectStore.Persist(source with { Document = parent });
        var reopened = ProjectStore.Open(saved.Path);
        var nested = reopened.Document.Sequence.Tracks.Single().Clips.Single();
        Assert.Equal(.25, nested.SourceIn.TotalSeconds);
        Assert.Equal(2, nested.Speed);
        // Keep the same intermediate surface on both sides to include identical alpha compositing.
        var original = reopened with { Document = reopened.Document with { Sequence = untrimmed } };
        using var reference = await FramePipeline.LoadAsync(original, default);
        using var preview = await FramePipeline.LoadAsync(reopened, default);
        // The parent starts at frame six. Each parent frame advances two source frames from source frame six.
        // Eighth-second boundaries are exactly representable under both time mappings.
        foreach (var frame in new[] { 24, 12, 18, 9, 27, 15, 24 })
        {
            var expected = await Draw(reference, 6 + (frame - 6) * 2);
            Assert.Equal(expected, await Draw(preview, frame));
        }
        using var frozen = await VersionExport.FreezeAsync(reopened, false);
        // Seek back into the first cue's fade, then advance beyond the second cue.
        foreach (var frame in new[] { 7, 24 })
        {
            var pixels = await Draw(preview, frame);
            if (frame == 7)
            {
                Assert.DoesNotContain(pixels.Where((_, i) => i % WIDTH >= WIDTH / 2), Ink);
                Assert.Contains(pixels, Ink);
            }
            else
            {
                AssertGlyphAndParticles(pixels, left: false);
            }
            var target = ExportTarget.Frame(Path.Combine(root.FullName, $"Nested-{frame}.png"), frame);
            await VideoExport.RunFrozenAsync(frozen, target, default, null, false, false, null, null, null, null);
            using var png = SKBitmap.Decode(target.FullPath);
            Assert.Equal(pixels, png.Pixels);
        }
    }

    private ProjectFile CreateSource()
    {
        var graph = VfxGraphs.Create("Stationary outlines");
        var nodes = graph.Graph.Nodes.Select(node => node.Kind switch
        {
            "VfxPoint" => NodeCatalog.Create("VfxTextOutline", 0, 0) with { Id = node.Id },
            "VfxEmit" => NodeInputs.WithValue(NodeInputs.WithValue(node, "burst", "0"), "rate", "120"),
            "VfxInitialize" => NodeInputs.WithValue(NodeInputs.WithValue(
                NodeInputs.WithVector(NodeInputs.WithVector(node, "velocity", default), "velocitySpread", default),
                "life", ".25"), "radius", ".015"),
            "VfxDraw" => node with { Color = 0xFFFF0000 },
            _ => node
        }).ToArray();
        graph = graph with { Graph = graph.Graph with { Nodes = nodes } };
        static AnimationCurve Offset(double x) => new(nameof(GlyphTransform.Offset), [new(0, new Vector2(x, 0))]);
        var text = new TextLayer("OO")
        {
            FontSize = 36, Color = 0xFF0000FF,
            Timing = [new(0, 1, .25, .75), new(1, 1, 1.25, 1.75) { Motion = 1 }],
            CueMotions = [[Offset(-37)], [Offset(37)]]
        };
        var clip = new Clip(Guid.NewGuid(), "Two rings", ClipKind.Text, 0, 2.25)
        {
            Text = text,
            Effects = [new(Guid.NewGuid(), graph.Id) { Role = EffectRole.VisualEffect }]
        };
        var document = new ProjectDocument("Two cues", WIDTH, 96, new(FPS))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Letters", TrackKind.Standard) { Clips = [clip] }] },
            Graphs = [graph]
        };
        return ProjectCreationService.Create(root.FullName, document);
    }

    private static bool Ink(SKColor pixel) => pixel.Red > 80 || pixel.Blue > 80;

    private static void AssertGlyphAndParticles(SKColor[] pixels, bool left)
    {
        var side = pixels.Where((_, index) => left ? index % WIDTH < WIDTH / 2 : index % WIDTH >= WIDTH / 2);
        Assert.Contains(side, pixel => pixel.Blue > 150 && pixel.Red < 50);
        Assert.Contains(side, pixel => pixel.Red > 100);
        // Neither unshifted ring nor its original emission mask should remain in the middle.
        Assert.DoesNotContain(pixels.Where((_, i) => Math.Abs(i % WIDTH - WIDTH / 2) < 28), Ink);
    }

    private static async Task<SKColor[]> Draw(FramePipeline pipeline, int index)
    {
        var draw = await pipeline.EvaluatePreviewAsync(new(index, new(FPS)), default, new());
        using var pixels = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(pixels);
        draw(canvas);
        return pixels.Pixels;
    }

    public void Dispose() => root.Delete(true);
}
