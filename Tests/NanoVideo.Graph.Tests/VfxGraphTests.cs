using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;
using NanoVideo.Localization;

namespace NanoVideo.Graph.Tests;

public sealed class VfxGraphTests
{
    [Fact]
    public void PresetsAreIndependentGraphsWithStableAnimatedInputsAndLocalizedPorts()
    {
        var all = VfxPresets.All;
        Assert.Equal(["VfxSnow", "VfxFireflies", "VfxStardust"], all.Select(VfxPresets.NameId));
        Assert.Equal(3, all.Select(a => a.Id).Distinct().Count());
        foreach (var graph in all)
        {
            Assert.Equal(GraphKind.Vfx, graph.Kind);
            Assert.Empty(GraphCompiler.Validate(graph.Graph));
            var program = VfxGraphs.Compile(graph, []);
            var ports = Subgraphs.Ports(graph);
            var rate = Assert.Single(ports, p => VfxPresets.PortId(graph, p) == "VfxRate");
            var wind = Assert.Single(ports, p => VfxPresets.PortId(graph, p) == "VfxWind");
            var instance = new EffectInstance(Guid.NewGuid(), graph.Id)
            {
                VectorParameters = new() { [wind.Id] = new(.3, .1) },
                Curves = [new(rate.Id, [new(0, 1), new(1, 11)])]
            };
            var constant = program.Bind(new());
            Assert.Same(constant(0), constant(1));
            var animated = program.Bind(new() { Instance = instance });
            Assert.Equal(1, animated(0).Rate);
            var sample = animated(.5);
            Assert.Equal(6, sample.Rate, 8);
            Assert.Equal(new(.3, .1), sample.Wind);
            Assert.NotEqual(sample.Rate, program.Evaluate(.5).Rate);
            Assert.NotEmpty(new VfxSimulation().Seek(0, t => program.Evaluate(t)).Particles);
            var copy = EffectGraphs.Copy(VfxPresets.Localize(graph), "Copied");
            Assert.Null(VfxPresets.NameId(copy));
            var reloaded = JsonSerializer.Deserialize<GraphAsset>(JsonSerializer.Serialize(copy))!;
            Assert.Equal(graph.Graph.Nodes.Select(n => n.Id), reloaded.Graph.Nodes.Select(n => n.Id));
            Assert.Equal(program.Evaluate(1), VfxGraphs.Compile(reloaded, []).Evaluate(1));
            foreach (var port in ports)
            {
                Assert.All(LanguageCatalog.Packs, pack => Assert.True(pack.Strings.ContainsKey(VfxPresets.PortId(graph, port)!)));
            }
        }
    }

    [Fact]
    public void ParticleDependentForceUsesTheConnectedMathSubgraph()
    {
        var graph = VfxGraphs.Create("Field");
        var attr = NodeCatalog.Create("VfxParticle", 0, 0);
        var field = NodeCatalog.Create("VfxField", 0, 0);
        var motion = graph.Graph.Nodes.Single(n => n.Kind == "VfxMotion");
        var first = Subgraphs.Port(true, "X", "Number", 0, 0);
        var subtract = NodeCatalog.Create("Math", 0, 0)
            with { Settings = new() { ["Operation"] = "Subtract", ["a"] = ".5" } };
        var result = Subgraphs.Port(false, "Force", "Number", 0, 0);
        var child = new GraphAsset(Guid.NewGuid(), "To center", new([first, subtract, result],
        [
            new(first.Id, "value", subtract.Id, "b"), new(subtract.Id, "value", result.Id, "value")
        ]));
        var subgraph = Subgraphs.Instance(child, 0, 0);
        var asset = graph with { Graph = new([.. graph.Graph.Nodes, attr, field, subgraph],
        [
            .. graph.Graph.Connections,
            new(attr.Id, "position.X", subgraph.Id, first.Id.ToString("N")),
            new(subgraph.Id, result.Id.ToString("N"), field.Id, "acceleration.X"),
            new(attr.Id, "velocity.Y", field.Id, "acceleration.Y"),
            new(field.Id, "force", motion.Id, "force")
        ]) };
        var settings = VfxGraphs.Compile(asset, [child]).Evaluate(.5);
        var particle = new VfxParticle(0, new(.75, .5), new(0, .1), 0, 1, .01, 0);
        Assert.Equal(new(-.25, .1), settings.Force!(particle));
        Assert.Equal(new(.25, .1), settings.Force!(particle with { Position = new(.25, .5) }));
        var invalid = asset with { Graph = asset.Graph with
        {
            Connections = [.. asset.Graph.Connections, new(attr.Id, "age", motion.Id, "noise")]
        } };
        Assert.Throws<InvalidDataException>(() => VfxGraphs.Compile(invalid, [child]));
    }

    [Theory]
    [InlineData("VfxBeat", 3)]
    [InlineData("VfxMarker", 2)]
    [InlineData("VfxNote", 4)]
    public void TriggersCountHalfOpenIntervalsExactlyOnce(string kind, int expected)
    {
        var graph = VfxGraphs.Create("Events");
        var trigger = NodeCatalog.Create(kind, 0, 0);
        var emitter = graph.Graph.Nodes.Single(n => n.Kind == "VfxEmit");
        var silent = NodeInputs.WithValue(NodeInputs.WithValue(emitter, "burst", "0"), "rate", "0");
        var midi = NodeCatalog.Create("Midi", 0, 0);
        List<Connection> wires = [.. graph.Graph.Connections, new(trigger.Id, "events", emitter.Id, "events")];
        if (kind == "VfxNote")
        {
            wires.Add(new(midi.Id, "notes", trigger.Id, "notes"));
        }
        var asset = graph with { Graph = new([.. graph.Graph.Nodes.Select(n => n.Id == emitter.Id ? silent : n), midi, trigger],
            [.. wires]) };
        var inputs = new VfxInputs
        {
            Notes = (_, a, b) => new[] { 0, .5, .5, .995 }.Count(n => n > a && n <= b),
            Markers = (_, a, b) => new[] { .73, 1 }.Count(n => n > a && n <= b)
        };
        var program = VfxGraphs.Compile(asset, []);
        var simulation = new VfxSimulation();
        var bound = program.Bind(inputs);
        var first = simulation.Seek(1, bound);
        Assert.Equal(expected, first.Particles.Length);
        simulation.Seek(.677, t => program.Evaluate(t, inputs));
        Assert.Equal(first.Particles, simulation.Seek(1, t => program.Evaluate(t, inputs)).Particles);
    }

    [Fact]
    public void CompilerRejectsMissingParticleStagesAndCrossDomainOutput()
    {
        var graph = VfxGraphs.Create("Invalid");
        var disconnected = graph with { Graph = graph.Graph with { Connections = graph.Graph.Connections[1..] } };
        Assert.Throws<InvalidDataException>(() => VfxGraphs.Compile(disconnected, []));
        var generator = EffectGraphs.Create(GraphKind.Generator, "Other");
        Assert.Throws<InvalidDataException>(() => VfxGraphs.Compile(generator with { Kind = GraphKind.Vfx }, []));
        Assert.Throws<InvalidDataException>(() => VfxGraphs.Compile(graph with { Kind = GraphKind.Filter }, []));
    }
}
