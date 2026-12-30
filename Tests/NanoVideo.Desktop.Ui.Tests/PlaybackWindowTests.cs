namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackWindowTests
{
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
