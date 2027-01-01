using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class TimelineEditTests
{
    private readonly Clip a = new(Guid.NewGuid(), "A", ClipKind.Video, 0, 10);
    private readonly Clip b = new(Guid.NewGuid(), "B", ClipKind.Image, 10, 10);
    private readonly Clip c = new(Guid.NewGuid(), "C", ClipKind.Image, 20, 5);
    private readonly EffectInstance effect = new(Guid.NewGuid(), Guid.NewGuid());

    private TimelineSequence Sequence => new()
    {
        Tracks =
        [
            new(Guid.NewGuid(), "art", TrackKind.Standard) { Clips = [a, b, c] },
            new(Guid.NewGuid(), "midi", TrackKind.Standard)
            {
                Clips = [new(Guid.NewGuid(), "score", ClipKind.Midi, 0, 90)]
            }
        ],
        Markers = [new(Guid.NewGuid(), "II", 9, MarkerKind.Chapter)]
    };

    [Theory]
    [InlineData(true, 18, 19)]
    [InlineData(false, 20, 20)]
    public void RippleChangesOnlyLaterClips(bool ripple, double first, double second)
    {
        var initial = Sequence;
        var cut = TimelineEdit.SetTransition(initial, a.Id, b.Id, 2, effect, ripple);
        var shorter = TimelineEdit.SetTransition(cut, a.Id, b.Id, 1, effect, ripple);
        var removed = TimelineEdit.SetTransition(shorter, a.Id, b.Id, 0, effect, ripple);
        Assert.Equal(first, cut.Tracks[0].Clips[2].Start.TotalSeconds);
        Assert.Equal(second, shorter.Tracks[0].Clips[2].Start.TotalSeconds);
        Assert.Equal(initial.Tracks[0].Clips, removed.Tracks[0].Clips);
        Assert.Same(initial.Tracks[1], cut.Tracks[1]);
        Assert.Same(initial.Markers, cut.Markers);
        Assert.Equal(first + 5, new TimelineEngine(cut).Duration.TotalSeconds);
        Assert.Equal(20, initial.Tracks[0].Clips[2].Start);
    }

    [Fact]
    public void RejectsTripleAndForeignOverlap()
    {
        var cut = TimelineEdit.SetTransition(Sequence, a.Id, b.Id, 8, effect, ripple: true);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.SetTransition(cut, b.Id, c.Id, 3, effect));
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Move(cut, a.Id, cut.Tracks[1].Id, 0));
    }

    [Fact]
    public void TrimAndStretchMapSourceTimeDifferently()
    {
        var trimmed = TimelineEdit.Resize(Sequence, a.Id, 2, 8, false, false);
        Assert.Equal(2, trimmed.Tracks[0].Clips[0].SourceIn);
        var stretched = TimelineEdit.Resize(Sequence, a.Id, 0, 20, true, ripple: true);
        Assert.Equal(.5, stretched.Tracks[0].Clips[0].Speed);
        Assert.Equal(20, stretched.Tracks[0].Clips[1].Start);
    }

    [Fact]
    public void RepeatAndReverseQueriesAreDeterministic()
    {
        var rate = new FrameRate(30000, 1001);
        var engine = new TimelineEngine(Sequence);
        Assert.Equal(3603.6, engine.AtFrame(108000, rate).Seconds, 8);
        var curve = new AnimationCurve("Opacity", [new(0, 0) { Interpolation = InterpolationKind.Smooth }, new(2, 1)]);
        Assert.Equal(.5, curve.Evaluate(1));
        Assert.Equal(1, curve.Evaluate(2));
        Assert.Equal(.5, curve.Evaluate(1));
    }
}
