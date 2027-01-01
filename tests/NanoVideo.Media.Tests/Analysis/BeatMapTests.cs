using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media.Tests;

public sealed class BeatMapTests
{
    [Fact]
    public void ManualTempoAndFirstBeatUseTheHalfOpenSourceRange()
    {
        var map = BeatMap.Manual(120, .25, 2.25);
        Assert.Equal(new VideoTime[] { .25, .75, 1.25, 1.75 }, map.Points);
        Assert.True(map.IsValid);
        Assert.True(map.IsReliable);
        Assert.Equal(-.5, map.BeatAt(0));
        Assert.Equal(1.5, map.BeatAt(1));
        Assert.Equal(4, map.BeatAt(2.25));
        var shifted = map.SetFirst(.75, 2.25);
        Assert.Equal(new VideoTime[] { .75, 1.25, 1.75 }, shifted.Points);
        Assert.Equal(.25, map.FirstBeatSeconds.TotalSeconds);
        Assert.Empty(BeatMap.Manual(100, 5, 5).Points);
        Assert.Empty(BeatMap.Manual(100, 0, 0).Points);
        Assert.Equal(0, BeatMap.Empty.BeatAt(10));
        Assert.False(BeatMap.Empty.IsReliable);
    }

    [Fact]
    public void LocalEditsDoNotRewriteOriginalOrQuantizeTheOtherBeats()
    {
        var original = new BeatMap(120, [0, .5, 1.3, 2], .82);
        var doubled = original.ScaleTempo(2, 2.25);
        Assert.Equal(240, doubled.Bpm);
        Assert.Equal(new VideoTime[] { 0, .25, .5, .9, 1.3, 1.65, 2 }, doubled.Points);
        Assert.Equal(original.Points, doubled.ScaleTempo(.5, 2.25).Points);
        Assert.Equal(2, original.BeatAt(1.3));
        Assert.Equal(1.5, original.BeatAt(.9), 10);
        var revised = original.Add(.8).Move(2, .81234).Remove(1);
        Assert.Equal(new VideoTime[] { 0, .81234, 1.3, 2 }, revised.Points);
        Assert.Equal(new VideoTime[] { 0, .5, 1.3, 2 }, original.Points);
        Assert.Same(original, original.Add(.5));
        Assert.Same(original, original.Move(0, .5));
        Assert.Empty(BeatMap.Empty.Add(.2).Remove(0).Points);
        Assert.Equal(120, BeatMap.Empty.Add(.1).Add(.6).Bpm);
        var json = JsonSerializer.Serialize(revised);
        using var data = JsonDocument.Parse(json);
        Assert.Equal(new[] { "Bpm", "Points", "Confidence" }, data.RootElement.EnumerateObject().Select(p => p.Name));
        var restored = JsonSerializer.Deserialize<BeatMap>(json)!;
        Assert.Equal(revised.Points, restored.Points);
        Assert.Equal(.82, restored.Confidence);
    }

    [Fact]
    public void NonFiniteOrInvalidDataDoesNotBecomeAReliableGrid()
    {
        Assert.False(new BeatMap(120, [.5, .3]).IsValid);
        Assert.False(new BeatMap(120, [.5, .5]).IsValid);
        Assert.False(new BeatMap(120, [double.NaN]).IsValid);
        Assert.False(new BeatMap(0, [1, 2]).IsValid);
        Assert.False(new BeatMap(90, [0], 1.1).IsValid);
        Assert.Throws<ArgumentOutOfRangeException>(() => BeatMap.Manual(double.NaN, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BeatMap.Manual(0, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BeatMap.Empty.Add(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BeatMap.Empty.Move(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BeatMap.Empty.ScaleTempo(3, 1));
    }
}
