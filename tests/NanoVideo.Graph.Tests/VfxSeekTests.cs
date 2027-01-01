using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;

namespace NanoVideo.Graph.Tests;

public sealed class VfxSeekTests
{
    [Theory]
    [InlineData("VfxMarker")]
    [InlineData("VfxNote")]
    public void SparseEventsKeepExactStepsAndRandomSequencesAcrossReverseSeeks(string kind)
    {
        var graph = VfxGraphs.Create("Sparse events");
        var emitter = graph.Graph.Nodes.Single(n => n.Kind == "VfxEmit");
        var trigger = NodeCatalog.Create(kind, 0, 0);
        var midi = NodeCatalog.Create("Midi", 0, 0);
        List<Connection> edges = [.. graph.Graph.Connections, new(trigger.Id, "events", emitter.Id, "events")];
        if (kind == "VfxNote")
        {
            edges.Add(new(midi.Id, "notes", trigger.Id, "notes"));
        }
        var nodes = graph.Graph.Nodes.Select(n => n.Kind switch
        {
            "VfxEmit" => n with { Settings = new() { ["rate"] = "9", ["burst"] = "44", ["perEvent"] = "116" } },
            "VfxInitialize" => NodeInputs.WithValue(n, "life", "5"),
            _ => n
        });
        var program = VfxGraphs.Compile(graph with { Graph = new([.. nodes, trigger, midi], [.. edges]) }, []);
        var samples = 0;
        int Count(VisualNode source, double from, double to)
        {
            Assert.Equal(kind == "VfxMarker" ? trigger.Id : midi.Id, source.Id);
            ++samples;
            return (from < 0 && to >= 0 ? 1 : 0) + (from < 232.125 && to >= 232.125 ? 2 : 0);
        }
        var inputs = new VfxInputs { Markers = Count, Notes = Count };
        var bound = program.Bind(inputs);
        var simulation = new VfxSimulation();
        simulation.Seek(41, bound);
        samples = 0;
        var frame = simulation.Seek(233, bound);
        Assert.Equal(192 * VfxSimulation.STEPS_PER_SECOND, samples);
        Assert.Equal(45 + 2 * 116, frame.Particles.Length);
        simulation.Seek(231.75, bound);
        var expected = new VfxSimulation();
        expected.Restore(simulation.Capture());
        foreach (var time in new[] { 232.124, 232.125, 232.126, 233, 233.123 })
        {
            var reference = expected.Seek(time, t => program.Evaluate(t, inputs));
            var actual = simulation.Seek(time, bound);
            Assert.Equal(reference.Settings, actual.Settings);
            Assert.Equal(reference.Particles, actual.Particles);
        }
        Assert.Same(bound(.125), bound(233));
    }

    [Fact]
    public void SilentIntervalsStillEvaluateAnimatedInputs()
    {
        var graph = VfxGraphs.Create("Animated");
        var emitter = graph.Graph.Nodes.Single(n => n.Kind == "VfxEmit");
        var trigger = NodeCatalog.Create("VfxMarker", 0, 0);
        var rate = Subgraphs.Port(true, "Rate", "Number", 0, 0);
        var program = VfxGraphs.Compile(graph with
        {
            Graph = new([.. graph.Graph.Nodes, trigger, rate], [.. graph.Graph.Connections,
                new(trigger.Id, "events", emitter.Id, "events"), new(rate.Id, "value", emitter.Id, "rate")])
        }, []);
        var inputs = new VfxInputs
        {
            Instance = new(Guid.NewGuid(), graph.Id)
            {
                Curves = [new(rate.Id.ToString("N"), [new(0, 3), new(1, 17)])]
            }
        };
        var sample = program.Bind(inputs);
        Assert.Equal(3, sample(0).Rate);
        Assert.Equal(17, sample(1).Rate);
        var driven = program.Bind(new() { Value = (_, time) => new PropertyValue(10 + time) });
        Assert.Equal(10, driven(0).Rate);
        Assert.Equal(11, driven(1).Rate);
    }

    [Fact]
    public void SupersededSimulationResumesAtTheIncompleteTickWithUnchangedTrails()
    {
        var settings = new VfxSettings
        {
            Rate = 6.5, Burst = 4, Lifetime = 3, Seed = 23, Velocity = new(.02, -.03),
            Noise = .04, Wind = new(-.01, .02), Drag = .05, TrailSeconds = .12
        };
        var simulation = new VfxSimulation();
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => simulation.Seek(17, t =>
        {
            if (t >= 2.75)
            {
                cancel.Cancel();
            }
            return settings;
        }, cancel.Token));
        Assert.Equal(330, simulation.FirstSampleTick(10));
        // With all particles far from the boundary the collision solver is an independent motion reference.
        var reference = new VfxSimulation();
        var bounded = settings with { Bounds = true };
        foreach (var time in new[] { 3.125, 2.105, 4.3 })
        {
            var resumed = simulation.Seek(time, _ => settings);
            var expected = reference.Seek(time, _ => bounded);
            Assert.Equal(expected.Particles, resumed.Particles);
            Assert.Equal(expected.Trails, resumed.Trails);
        }
    }
}
