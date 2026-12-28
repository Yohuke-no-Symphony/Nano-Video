using VisualMusic.Core.Frames;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Graph.Tests;

public sealed class MusicAnimationTests
{
    [Theory]
    [InlineData("Spectrum")]
    [InlineData("DualSpectrum")]
    public async Task BandMeasuresOnlyTheSelectedBinsAndWeightsPartialOverlap(string kind)
    {
        var spectrum = NodeCatalog.Create(kind, 0, 0);
        var band = NodeCatalog.Create("SpectrumBand", 0, 0);
        band = NodeInputs.WithValue(band, "start", "0.375");
        band = NodeInputs.WithValue(band, "end", "0.75");
        var graph = new NodeGraph([spectrum, band], [new(spectrum.Id, "series", band.Id, "series")]);
        var program = new FlowProgram<object>(graph, band.Id);
        async Task<double> Measure(string port, float[] data) => Assert.IsType<double>(await program.EvaluateAsync(
            new(0, new(60)), 1, port, step =>
            {
                step.Set("series", data);
                return ValueTask.CompletedTask;
            }));

        float[] data = [99, -3, 4, 99];
        Assert.Equal(4, await Measure("peak", data));
        Assert.Equal(Math.Sqrt((.5 * 9 + 16) / 1.5), await Measure("rms", data), 10);
        Assert.Equal(5, await Measure("peak", [0, -5, 1, 0]));
        Assert.Equal(0, await Measure("rms", []));
        Assert.Equal(0, await Measure("peak", []));
        Assert.Equal(0, await Read(band, "peak", 0));
    }

    [Fact]
    public async Task EmptyFractionalBandHasNoPeak()
    {
        var band = NodeInputs.WithValue(NodeCatalog.Create("SpectrumBand", 0, 0), "start", "0.25");
        var spectrum = NodeCatalog.Create("Spectrum", 0, 0);
        var graph = new NodeGraph([spectrum, band], [new(spectrum.Id, "series", band.Id, "series")]);
        var program = new FlowProgram<object>(graph, band.Id);
        var peak = await program.EvaluateAsync(new(0, new(60)), 1, "peak", step =>
        {
            step.Set("series", new float[] { 1, 2, 3 });
            return ValueTask.CompletedTask;
        });
        Assert.Equal(0d, peak);
    }

    [Fact]
    public async Task TimeRoundingDoesNotDropABeat()
    {
        var beat = NodeInputs.WithValue(NodeCatalog.Create("Beat", 0, 0), "offset", "0.2");
        Assert.Equal(1, await Read(beat, "index", .7));
        Assert.Equal(0, await Read(beat, "phase", .7));
    }

    [Fact]
    public async Task BeatClockAcceptsTimeOverridesAndKeepsPhaseAcrossSeeks()
    {
        var beat = NodeCatalog.Create("Beat", 0, 0);
        Assert.Equal("120", NodeInputs.Text(beat, "bpm"));
        Assert.Empty(NodeInputs.Text(beat, "seconds"));
        beat = NodeInputs.WithValue(beat, "offset", "0.1");
        Assert.Equal(-1, await Read(beat, "index", 0));
        Assert.Equal(.8, await Read(beat, "phase", 0), 10);
        Assert.Equal(1.5, await Read(beat, "beats", .85), 10);
        Assert.Equal(0, await Read(beat, "phase", .6), 10);
        var time = NodeCatalog.Create("Time", 0, 0);
        var graph = new NodeGraph([time, beat], [new(time.Id, "sourceSeconds", beat.Id, "seconds")]);
        var program = new FlowProgram<object>(graph, beat.Id);
        var range = new VideoRange(3.25, 5, true);
        var frame = range.Map(new(6, new(60)), 10);
        Assert.Equal(0, await Read(beat, "phase", frame.TimeSeconds), 10);
        Assert.Equal(.5, Assert.IsType<double>(await program.EvaluateAsync(frame, 1.75, "phase")), 10);
        var frozen = NodeInputs.WithValue(beat, "seconds", "0.1");
        Assert.Equal(0, await Read(frozen, "beats", 10));
        var invalid = NodeInputs.WithValue(beat, "bpm", "0");
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(invalid, "phase", 0));
    }

    [Theory]
    [InlineData(0, 0, .5, 0, 1)]
    [InlineData(.25, .25, 1, .5, 1)]
    [InlineData(.5, .5, .5, 1, 0)]
    [InlineData(-.25, .75, 0, .5, 0)]
    [InlineData(1, 0, .5, 0, 1)]
    public async Task OscillatorOutputsAreNormalizedAndPhaseWraps(double seconds, double phase, double sine,
        double triangle, double square)
    {
        var oscillator = NodeCatalog.Create("Oscillator", 0, 0);
        Assert.Equal(phase, await Read(oscillator, "phase", seconds), 10);
        Assert.Equal(sine, await Read(oscillator, "sine", seconds), 10);
        Assert.Equal(triangle, await Read(oscillator, "triangle", seconds), 10);
        Assert.Equal(square, await Read(oscillator, "square", seconds), 10);
        oscillator = NodeInputs.WithValue(oscillator, "frequency", "2");
        oscillator = NodeInputs.WithValue(oscillator, "shift", "-0.25");
        Assert.Equal(1, await Read(oscillator, "sine", .25), 10);
    }

    [Fact]
    public async Task PulseFollowsBeatPhaseInAnyFrameOrderAndCanRiseBeforeDecay()
    {
        var beat = NodeCatalog.Create("Beat", 0, 0);
        var pulse = NodeInputs.WithValue(NodeCatalog.Create("Pulse", 0, 0), "width", "0.5");
        var graph = new NodeGraph([beat, pulse], [new(beat.Id, "phase", pulse.Id, "phase")]);
        var program = new FlowProgram<object>(graph, pulse.Id);
        var values = await Task.WhenAll(new[] { 30, 0, 15, 12, 6, 3, 6 }.Select(frame =>
            program.EvaluateAsync(new(frame, new(48)), 2, "value").AsTask()));
        Assert.Equal([.5d, 1d, 0d, 0d, .5d, .75d, .5d], values.Cast<double>());
        var soft = NodeInputs.WithValue(pulse, "attack", "0.5");
        Assert.Equal(.5, await Read(soft, "value", .125), 10);
        Assert.Equal(1, await Read(soft, "value", .25));
        Assert.Equal(.5, await Read(soft, "value", .375), 10);
        Assert.Equal(1, await Read(soft, "gate", .375));
        Assert.Equal(0, await Read(soft, "gate", .5));
        Assert.Equal(0, await Read(NodeInputs.WithValue(soft, "width", "0"), "value", 0));
    }

    private static async Task<double> Read(VisualNode node, string output, double seconds)
    {
        var frame = new FrameContext(0, new(60)) { AnimationSeconds = seconds };
        var program = new FlowProgram<object>(new([node], []), node.Id);
        return Assert.IsType<double>(await program.EvaluateAsync(frame, 10, output));
    }
}
