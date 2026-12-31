using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Timeline.Tests;

public sealed class BeatFollowTests
{
    private readonly Clip audio = new(Guid.NewGuid(), "配乐", ClipKind.Audio, 0, 24);
    private readonly Clip title = new(Guid.NewGuid(), "标题", ClipKind.Shape, 4, 2)
    {
        Shape = new(),
        Curves = [new("Position", [new(.4, new Vector2(5, 7)), new(.8, new Vector2(9, 12))])]
    };
    private readonly TimelineMarker chapter = new(Guid.NewGuid(), "月升", 8, MarkerKind.Chapter);
    private readonly BeatMap oldBeats = BeatMap.Manual(120, 0, 24);
    private readonly BeatMap newBeats = BeatMap.Manual(96, 0, 24);

    [Fact]
    public void MovesOnlyTheRequestedChapterAndPreservesTimingByDefault()
    {
        var sequence = Sequence();
        Assert.Same(sequence, Apply(sequence, BeatFollowTargets.Empty));
        var targets = new BeatFollowTargets([], [chapter.Id], []);
        var result = Apply(sequence, targets);
        Assert.Equal(10, result.Markers[0].Start);
        Assert.Equal(10, Apply(sequence, targets).Markers[0].Start);
        Assert.Same(sequence.Tracks, result.Tracks);
        Assert.Equal(24, new TimelineEngine(result).Duration);
    }

    [Fact]
    public void ParentAndSelectedKeyMoveOnceAndOtherLocalKeysPreserveBothAxes()
    {
        var sequence = Sequence();
        var targets = new BeatFollowTargets([title.Id, title.Id], [chapter.Id], [Key(.4), Key(.4)]);
        var details = new List<BeatFollowMove>();
        var result = Apply(sequence, targets, details);
        var item = result.Tracks[1].Clips[0];
        Assert.Equal(3, details.Count);
        Assert.Equal(5, item.Start);
        Assert.Equal(2, item.Duration);
        Assert.Equal(.5, item.Curves[0].Keys[0].Time, 8);
        Assert.Equal(5.5, item.Start + item.Curves[0].Keys[0].Time, 8);
        Assert.Same(title.Curves[0].Keys[1], item.Curves[0].Keys[1]);
        Assert.Equal(.8, item.Curves[0].Keys[1].Time.TotalSeconds);
        Assert.Equal(title.Curves[0].Keys[0].Vector, item.Curves[0].Keys[0].Vector);
        Assert.Equal(4, sequence.Tracks[1].Clips[0].Start);
    }

    [Fact]
    public void PiecewiseBeatIntervalsRespectSourceInAudioOffsetAndPlaybackSpeed()
    {
        var before = new BeatSource(audio with { SourceIn = 10 }, new(120, [10, 10.5, 11]));
        var after = new BeatSource(audio with { SourceIn = 20 }, new(96, [20, 20.7, 21.1]));
        Assert.Equal(.9, after.TimeAt(before.RelativeBeat(.75)), 8);
        before = new(audio with { Start = 3, SourceIn = 10.25, Speed = 2 }, new(120, [10, 10.5, 11]), .25);
        after = new(audio with { Start = 1, SourceIn = 20.125, Speed = .5 }, new(96, [20, 20.7, 21.1]), .125);
        Assert.Equal(2.8, after.TimeAt(before.RelativeBeat(3.375)), 8);
        Assert.Throws<InvalidOperationException>(() => before.RelativeBeat(3.51));
        Assert.Throws<InvalidOperationException>(() => after.TimeAt(2.01));
    }

    [Fact]
    public void UnreliableOrUncoveredMapsNeverExtrapolateAtEitherEdge()
    {
        var weak = new BeatSource(audio, oldBeats with { Confidence = .5 });
        var late = new BeatSource(audio, BeatMap.Manual(120, .1, 24));
        Assert.Throws<InvalidOperationException>(() => weak.RelativeBeat(2));
        Assert.Throws<InvalidOperationException>(() => late.RelativeBeat(2));
        Assert.Throws<InvalidOperationException>(() => new BeatSource(audio, newBeats).TimeAt(39));
        Assert.Throws<InvalidOperationException>(() => new BeatSource(audio, oldBeats).RelativeBeat(23.9));
        Assert.Throws<InvalidOperationException>(() => new BeatSource(audio, BeatMap.Empty).TimeAt(2));
    }

    [Fact]
    public void CollisionWithAnUnselectedChapterRejectsTheEntireGroup()
    {
        var sequence = Sequence() with
        {
            Markers = [chapter, new(Guid.NewGuid(), "夜风", 10, MarkerKind.Chapter)]
        };
        var error = Assert.Throws<InvalidOperationException>(() => Apply(sequence, new([title.Id], [chapter.Id], [Key(.4)])));
        Assert.Contains("夜风", error.Message);
        Assert.Contains("月升", error.Message);
        Assert.Contains("10", error.Message);
        Assert.Equal(4, sequence.Tracks[1].Clips[0].Start);
        Assert.Equal(8, sequence.Markers[0].Start);
        var moved = Apply(sequence, new([], sequence.Markers.Select(m => m.Id).ToArray(), []));
        Assert.Equal([10d, 12.5], moved.Markers.Select(item => item.Start));
    }

    [Fact]
    public void LockedTracksOverlapsInvalidTransitionsAndKeyCollisionsRejectWithoutMovingNeighbors()
    {
        var sequence = Sequence();
        var picture = sequence.Tracks[1];
        var target = new BeatFollowTargets([title.Id], [], [Key(.4)]);
        void Reject(Track track)
        {
            var input = sequence with { Tracks = [sequence.Tracks[0], track] };
            var error = Assert.Throws<InvalidOperationException>(() => Apply(input, target));
            Assert.Contains("标题", error.Message);
            Assert.Equal(4, input.Tracks[1].Clips[0].Start);
        }
        Reject(picture with { Locked = true });
        var other = title with { Id = Guid.NewGuid(), Start = 6 };
        Reject(picture with { Clips = [title, other] });
        Reject(picture with
        {
            Clips = [title, other with { Start = 5.5 }],
            Transitions = [new(Guid.NewGuid(), title.Id, other.Id, .5, new(Guid.NewGuid(), Guid.NewGuid()))]
        });
        var collision = title with
        {
            Curves = [new("Position", [.. title.Curves[0].Keys[..1], new(.5, new Vector2(2, 3))])]
        };
        Reject(picture with { Clips = [collision] });
        Assert.Throws<InvalidOperationException>(() => Apply(sequence, new([audio.Id], [], [])));
    }

    [Fact]
    public void EffectKeysDeductBothTheMovedParentAndEffectStart()
    {
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Start = .2, Duration = 1,
            Curves = [new("Gain", [new(.2, .5)])]
        };
        var sequence = Sequence();
        sequence = sequence with
        {
            Tracks = [sequence.Tracks[0], sequence.Tracks[1] with { Clips = [title with { Effects = [effect] }] }]
        };
        var result = Apply(sequence, new([title.Id], [], [new(new(effect.Id, "Gain"), .2)]));
        var item = result.Tracks[1].Clips[0];
        Assert.Equal(.3, item.Effects[0].Curves[0].Keys[0].Time, 8);
        Assert.Same(title.Curves, item.Curves);
    }

    private TimelineSequence Sequence() => new()
    {
        Tracks = [new(Guid.NewGuid(), "Audio", TrackKind.Standard) { Clips = [audio] },
            new(Guid.NewGuid(), "Video", TrackKind.Standard) { Clips = [title] }],
        Markers = [chapter]
    };

    private KeyframeAddress Key(double seconds) => new(new(title.Id, "Position"), seconds);

    private TimelineSequence Apply(TimelineSequence sequence, BeatFollowTargets targets, List<BeatFollowMove>? preview = null) =>
        BeatFollow.Apply(sequence, targets, new(audio, oldBeats), new(audio, newBeats), new(60), 48000, preview ?? []);
}
