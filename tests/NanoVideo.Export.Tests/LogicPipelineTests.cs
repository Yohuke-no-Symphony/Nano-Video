using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class LogicPipelineTests
{
    [Fact]
    public async Task PropertyAndScriptOutputsSurviveReloadSeekAndDisableWithoutChangingAuthoredValues()
    {
        var root = Directory.CreateTempSubdirectory("nv-driver-graph-");
        var input = Subgraphs.Port(true, "Offset", "Vector2", 20, 20, new Vector2(3, 4));
        var read = GraphBlackboard.Read(input, 120, 10);
        var output = Subgraphs.Port(false, "Position", "Vector2", 360, 10);
        var property = new GraphAsset(Guid.NewGuid(), "Position",
            new([input, read, output], [new(read.Id, "value", output.Id, "value")])) { Kind = GraphKind.Property };
        var script = LogicGraphs.Create(GraphKind.Script, "Enter");
        var enter = ComponentCatalog.Get(EffectRole.ScriptMachine).Create(Guid.NewGuid(), script.Id);
        var motion = ComponentCatalog.Get(EffectRole.PropertyGraph).Create(Guid.NewGuid(), property.Id) with
        {
            VectorParameters = new() { [input.Id.ToString("N")] = new(2, 1) }
        };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, .5, 2)
        {
            Shape = new() { Fill = 0xFFFF0000 },
            Transform = new() { Opacity = .4 },
            Effects = [motion, enter],
            Drivers = new()
            {
                ["Position"] = [new(Guid.NewGuid(), DriverOperation.Replace)
                {
                    ControllerId = motion.Id, Output = output.Id.ToString("N")
                }],
                ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Replace)
                {
                    ControllerId = enter.Id, Output = Subgraphs.Ports(script).Single(p => p.IsOutput).Id
                }]
            }
        };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Graph", 48, 32, new(30))
        {
            Graphs = [property, script],
            Sequence = new() { Tracks = [track] }
        };
        try
        {
            var project = ProjectStore.Open(ProjectCreationService.Create(root.FullName, document).Path);
            document = project.Document;
            using var pipeline = await FramePipeline.LoadAsync(project, default);
            var inputs = pipeline.PropertyInputs(document);
            Assert.Equal(.4, inputs.At(.45).Read(clip.Id, "Opacity").Scalar);
            Assert.Equal(new Vector2(2, 1), inputs.At(.5).Read(clip.Id, "Position").Vector);
            Assert.Equal(1, inputs.At(.5).Read(clip.Id, "Opacity").Scalar);
            Assert.Equal(0, inputs.At(1).Read(clip.Id, "Opacity").Scalar);
            async Task<SKColor> Center(int index)
            {
                var draw = await pipeline.EvaluateAsync(new(index, document.FrameRate), default);
                using var bitmap = new SKBitmap(document.Width, document.Height);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.GetPixel(24, 16);
            }
            var first = await Center(15);
            Assert.True(first.Red > (await Center(16)).Red + 100);
            Assert.Equal(first, await Center(15));
            var updated = document with
            {
                Sequence = Timeline.TimelineProperties.ChangeEffect(document.Sequence, enter.Id, e => e with { Enabled = false })
            };
            var disabled = new FramePropertySet(updated);
            Assert.Equal(.4, disabled.At(.5).Read(clip.Id, "Opacity").Scalar);
            Assert.Equal(.4, clip.Transform.Opacity);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void EventsAreSampledFromTheSourceClockAtFrameBoundaries()
    {
        var clock = new MusicController(Guid.NewGuid(), "Hits") { Beats = BeatMap.Manual(120, 0, 3) };
        var marker = new TimelineMarker(Guid.NewGuid(), "Cue", 1.003, MarkerKind.Point);
        var beat = NodeCatalog.Create("OnBeat", 0, 0);
        var cue = NodeCatalog.Create("OnMarker", 0, 100);
        var trigger = NodeCatalog.Create("Math", 300, 0);
        var output = Subgraphs.Port(false, "Hits", "Number", 400, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Signal", new([beat, cue, trigger, output],
        [
            new(beat.Id, "value", trigger.Id, "a"),
            new(cue.Id, "value", trigger.Id, "b"),
            new(trigger.Id, "value", output.Id, "value")
        ])) { Kind = GraphKind.Script };
        var signal = ComponentCatalog.Get(EffectRole.ScriptMachine).Create(Guid.NewGuid(), graph.Id)
            .Bind(beat.Id.ToString("N"), clock.Id).Bind(cue.Id.ToString("N"), marker.Id);
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, .25, 2)
        {
            Text = new("X"), Effects = [signal], Drivers = new()
            {
                ["Rotation"] = [new(Guid.NewGuid(), DriverOperation.Replace)
                {
                    ControllerId = signal.Id, Output = output.Id.ToString("N")
                }]
            }
        };
        var document = new ProjectDocument("Events", 40, 40, new(60))
        {
            Graphs = [graph], Range = new(.25, 2, true),
            Sequence = new()
            {
                Markers = [marker], Controllers = [clock],
                Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [clip] }]
            }
        };
        var inputs = new FramePropertySet(document);
        double Read(int index) => inputs.At(index / 60d).Read(clip.Id, "Rotation").Scalar;
        Assert.Equal(0, Read(59));
        Assert.Equal(1, Read(60));
        Assert.Equal(1, Read(61));
        Assert.Equal(0, Read(62));
        Assert.Equal(1, Read(60));
    }
}
