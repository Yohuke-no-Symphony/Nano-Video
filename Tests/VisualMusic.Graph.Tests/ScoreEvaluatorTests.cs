using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;

namespace VisualMusic.Graph.Tests;

public sealed class ScoreEvaluatorTests
{
    [Fact]
    public void FractionalRateHasExactSampleBoundaries()
    {
        var frame = new FrameContext(30000, new(30000, 1001));
        Assert.Equal(1001, frame.TimeSeconds);
        Assert.Equal(48048000, frame.SampleIndex(48000));
        Assert.Equal(frame.EndSeconds, (frame with { FrameIndex = 30001 }).TimeSeconds);
    }

    [Fact]
    public void AdjacentNotesRemainIndependentAcrossSeeks()
    {
        var rate = new FrameRate(60);
        IFrameEvaluator graph = new ScoreEvaluator(
            [new(40, 41, 0, 60, 1), new(40.0125, 40.025, 1, 64, 1)], 300, 960, 16);
        var before = graph.Evaluate(new(2388, rate));
        var now = graph.Evaluate(new(2400, rate));
        var next = graph.Evaluate(new(2401, rate));
        Assert.Equal(60, before[0].X - now[0].X);
        Assert.Equal(960, now[0].X);
        Assert.Equal(963.75f, now[1].X);
        Assert.Equal(3.75f, now[1].Width);
        Assert.NotEqual(now[0].Color, now[1].Color);
        Assert.Equal(next[0].Color, next[1].Color);
        Assert.Equal(before, graph.Evaluate(new(2388, rate)));
        Assert.Equal(now, graph.Evaluate(new(2400, rate)));
    }
}
