using NanoVideo.Desktop.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackWindowTests
{
    [Fact]
    public void RateSwitchGroupsLateNotificationsWithTheirActualGeneration()
    {
        var initial = new PreviewSample(100, new()) { Generation = 1 };
        var late = new PreviewSample(104, new()) { Generation = 1, Background = true };
        var switched = new PreviewSample(105, new()) { Generation = 2 };
        var completed = new PreviewSample(107, new()) { Generation = 2, Background = true };
        var restored = new PreviewSample(110, new()) { Generation = 3 };
        PreviewSample[] frames = [initial, late, switched, completed, restored];
        Assert.Same(switched, PlaybackWindow.FirstRequest(frames, 1));
        Assert.Equal([initial, late], PlaybackWindow.Segment(frames, 0, 1));
        Assert.Equal([switched, completed], PlaybackWindow.Segment(frames, 1, 3));
        Assert.Throws<InvalidOperationException>(() => PlaybackWindow.FirstRequest(frames, frames.Length));
    }

    [Theory]
    [InlineData(true, false, "cold", 600)]
    [InlineData(false, true, "warm", 600)]
    public void IsolatedLongRunsCoverTheWholeRequestedPhase(bool coldOnly, bool warmOnly, string expectedPhase, int seconds)
    {
        var runs = PlaybackWindow.Runs(seconds, coldOnly, warmOnly).ToArray();
        Assert.Equal((expectedPhase, seconds, true), Assert.Single(runs, run => run.Report));
        if (warmOnly)
        {
            Assert.Equal(("cold", 30, false), runs[0]);
        }
    }

    [Fact]
    public void CombinedRunKeepsTheOriginalWarmupAndSeparatesDeadlineMissesFromDrawGaps()
    {
        Assert.Equal([("cold", 30, true), ("warm", 600, true)], PlaybackWindow.Runs(600, false, false).ToArray());
        var slots = new long[] { 58, 59, 61, 65, 66, 89, 121 };
        Assert.Equal(30L, PlaybackWindow.LongestMiss(60, 120, slots));
        Assert.Equal(60L, PlaybackWindow.LongestMiss(60, 120, []));
        Assert.Equal(0L, PlaybackWindow.LongestMiss(58, 60, slots));
    }

    [Theory]
    [InlineData(30, 2.2, 31.2, false)]
    [InlineData(600, 615, 367.11, false)]
    [InlineData(600, 601.4, 601.15, true)]
    public void SequentialRunsRequireBothElapsedTimeAndAudioProgress(int seconds, double elapsed, double position,
        bool expected)
    {
        Assert.Equal(expected, PlaybackWindow.CompletedRun(seconds, elapsed, position));
    }

    [Theory]
    [InlineData(60, 60)]
    [InlineData(36059, 60)]
    [InlineData(25, 24)]
    [InlineData(30049, 50)]
    public void OnlyTheStartingBoundaryBelongsToTheWindow(long slot, int fps)
    {
        var start = slot / (double)fps;
        var end = (slot + 1) / (double)fps;
        Assert.Equal("early", PlaybackWindow.Status(slot, fps, Math.BitDecrement(start)));
        Assert.Equal("on-time", PlaybackWindow.Status(slot, fps, start));
        Assert.Equal("on-time", PlaybackWindow.Status(slot, fps, Math.BitDecrement(end)));
        Assert.Equal("late", PlaybackWindow.Status(slot, fps, end));
        Assert.Equal("on-time", PlaybackWindow.Status(slot + 1, fps, end));
    }

    [Theory]
    [InlineData(60, 25)]
    [InlineData(24, 62.5)]
    public void GapMustExceedOneAndAHalfFramesBeforeRounding(int fps, double threshold)
    {
        Assert.False(PlaybackWindow.IsLongGap(threshold, fps));
        Assert.True(PlaybackWindow.IsLongGap(Math.BitIncrement(threshold), fps));
    }
}
