using NanoVideo.Core.Frames;

namespace NanoVideo.Core.Tests;

public sealed class ComponentHistoryTests
{
    [Fact]
    public void LocatePreviousCompletedStepOnTheSameInstanceOnly()
    {
        using var history = new ComponentHistory<string, string>(100);
        history.Remember("A", 40, "last", 4);
        history.Remember("A", 10, "first", 5);
        history.Remember("B", 30, "other", 5);
        Assert.Null(history.Find("B", 29));
        Assert.Null(history.Find("C", 40));
        Assert.Equal((10L, "first"), history.Find("A", 10));
        Assert.Equal((10L, "first"), history.Find("A", 35));
        Assert.Equal((40L, "last"), history.Find("A", long.MaxValue));
        Assert.Equal(14, history.RetainedBytes);
    }

    [Fact]
    public void AccessMaintainsLruAcrossInstancesAndReleasesUnusedSnapshots()
    {
        using var history = new ComponentHistory<string, MemoryStream>(10);
        var recent = new MemoryStream();
        var old = new MemoryStream();
        var duplicate = new MemoryStream();
        var oversized = new MemoryStream();
        var latest = new MemoryStream();
        history.Remember("A", 10, recent, 5);
        history.Remember("B", 10, old, 5);
        history.Remember("A", 10, duplicate, 1);
        history.Remember("A", 10, recent, 5);
        history.Remember("A", 25, oversized, long.MaxValue);
        Assert.False(duplicate.CanRead);
        Assert.False(oversized.CanRead);
        Assert.Same(recent, history.Find("A", 28)?.State);
        history.Remember("A", 20, latest, 5);
        Assert.True(recent.CanRead);
        Assert.False(old.CanRead);
        Assert.Equal(2, history.Count);
        Assert.Equal(10, history.RetainedBytes);
        Assert.False(history.Contains("B", 10));
        history.Clear();
        Assert.False(recent.CanRead);
        Assert.False(latest.CanRead);
        Assert.Equal(0, history.Count);
        Assert.Equal(0, history.RetainedBytes);
    }
}
