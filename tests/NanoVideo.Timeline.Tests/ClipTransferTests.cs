using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class ClipTransferTests
{
    private readonly Clip a = new(Guid.NewGuid(), "A", ClipKind.Image, 1, 5);
    private readonly Clip b = new(Guid.NewGuid(), "B", ClipKind.Image, 4, 6);
    private readonly Clip c = new(Guid.NewGuid(), "C", ClipKind.Image, 10, 3);

    private Track Source => new(Guid.NewGuid(), "背景", TrackKind.Standard)
    {
        Clips = [a, b, c],
        Transitions =
        [
            new(Guid.NewGuid(), a.Id, b.Id, 2, new(Guid.NewGuid(), Guid.NewGuid())
            {
                Bindings = new() { ["Anchor"] = b.Id },
                Parameters = new() { ["Blend"] = .7 },
                Curves = [new("Blend", [new(0, 0), new(2, 1)])]
            })
        ]
    };

    [Fact]
    public void PasteKeepsInternalCutAndRipplesByVisibleWidthOnly()
    {
        var track = Source;
        var original = new TimelineSequence { Tracks = [track] };
        var sequence = TimelineEdit.Paste(original, track.Id, [a, b], 10, ripple: true);
        var updated = Assert.Single(sequence.Tracks);
        Assert.Equal([1d, 4d, 10d, 13d, 19d], updated.Clips.Select(clip => clip.Start));
        var cut = updated.Transitions.Single(t => t.LeftId == updated.Clips[2].Id);
        var source = track.Transitions[0];
        Assert.NotEqual(source.Id, cut.Id);
        Assert.NotEqual(source.Effect.Id, cut.Effect.Id);
        Assert.Equal(source.Effect.GraphId, cut.Effect.GraphId);
        Assert.Equal(updated.Clips[3].Id, cut.RightId);
        Assert.Equal(cut.RightId, cut.Effect.Bindings["Anchor"]);
        Assert.Equal(.7, cut.Effect.Parameters["Blend"]);
        Assert.NotSame(source.Effect.Parameters, cut.Effect.Parameters);
        Assert.NotSame(source.Effect.Curves[0].Keys, cut.Effect.Curves[0].Keys);
        Assert.Equal(10, track.Clips.Last().Start);
        Assert.Single(track.Transitions);
    }

    [Fact]
    public void ClipboardSurvivesDeletingOriginalAndRemapsCrossTrackBindings()
    {
        var track = Source;
        var extra = new Track(Guid.NewGuid(), "特效", TrackKind.Standard);
        var generator = new EffectInstance(Guid.NewGuid(), Guid.NewGuid()) { Bindings = new() { ["Anchor"] = a.Id } };
        var filter = new EffectInstance(Guid.NewGuid(), Guid.NewGuid());
        var effect = new Clip(Guid.NewGuid(), "E", ClipKind.Effect, 3, 4) { Generator = generator, Effects = [filter] };
        var empty = new TimelineSequence { Tracks = [track with { Clips = [], Transitions = [] }, extra] };
        var updated = TimelineEdit.Paste(empty, [(track.Id, [a, b]), (extra.Id, [effect])], track.Transitions, 8, false);
        Assert.Equal(8, updated.Tracks[0].Clips[0].Start);
        Assert.Single(updated.Tracks[0].Transitions);
        var clone = updated.Tracks[1].Clips.Single();
        Assert.Equal(10, clone.Start);
        Assert.NotEqual(generator.Id, clone.Generator!.Id);
        Assert.NotEqual(filter.Id, clone.Effects.Single().Id);
        Assert.Equal(updated.Tracks[0].Clips[0].Id, clone.Generator.Bindings["Anchor"]);
    }

    [Theory]
    [InlineData(true, 1, 11)]
    [InlineData(false, 10, 2)]
    public void MoveKeepsCutAndInstanceIdsAndRespectsRipple(bool ripple, double sourceStart, double destinationStart)
    {
        var track = Source;
        var other = new Track(Guid.NewGuid(), "目标", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "D", ClipKind.Image, 2, 6)]
        };
        var original = new TimelineSequence { Tracks = [track, other] };
        var destinations = new Dictionary<Guid, Guid> { [a.Id] = other.Id, [b.Id] = other.Id };
        var moved = TimelineEdit.Move(original, destinations, ripple ? 1 : 7, ripple);
        Assert.Equal(sourceStart, Assert.Single(moved.Tracks[0].Clips).Start.TotalSeconds);
        Assert.Empty(moved.Tracks[0].Transitions);
        var destination = moved.Tracks[1];
        Assert.Equal(destinationStart, destination.Clips.Single(item => item.Id == other.Clips[0].Id).Start.TotalSeconds);
        Assert.Equal(track.Transitions, destination.Transitions);
        Assert.Equal(3, destination.Clips.Single(item => item.Id == b.Id).Start -
            destination.Clips.Single(item => item.Id == a.Id).Start);
        Assert.Equal(3, track.Clips.Length);
        Assert.Single(other.Clips);
    }

    [Fact]
    public void SimultaneousMoveRejectsLockedDestinationAndKeepsOtherRowsUntouched()
    {
        var track = Source;
        var other = new Track(Guid.NewGuid(), "中间", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "D", ClipKind.Image, 1, 9)]
        };
        var group = new Track(Guid.NewGuid(), "组", TrackKind.Group) { Locked = true };
        var nested = new Track(Guid.NewGuid(), "底层", TrackKind.Standard) { ParentId = group.Id };
        var initial = new TimelineSequence { Tracks = [track, other, group, nested] };
        var destinations = new Dictionary<Guid, Guid>
        {
            [a.Id] = other.Id, [b.Id] = other.Id, [other.Clips[0].Id] = nested.Id
        };
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Move(initial, destinations, 0, false));
        Assert.Equal(3, initial.Tracks[0].Clips.Length);
        Assert.Empty(initial.Tracks.Last().Clips);
        var unlocked = TimelineProperties.ChangeTrack(initial, group.Id, t => t with { Locked = false });
        var moved = TimelineEdit.Move(unlocked, destinations, 0, false);
        Assert.Equal([a, b], moved.Tracks[1].Clips);
        Assert.Equal(track.Transitions, moved.Tracks[1].Transitions);
        Assert.Equal(other.Clips, moved.Tracks.Last().Clips);
    }
}
