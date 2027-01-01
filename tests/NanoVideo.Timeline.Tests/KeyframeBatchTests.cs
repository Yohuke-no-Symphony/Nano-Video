using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class KeyframeBatchTests
{
    private readonly Keyframe vector = new(.5, new Vector2(8, 15))
    {
        Interpolation = InterpolationKind.Cubic, InTangent = 2, OutTangent = -1,
        InterpolationY = InterpolationKind.Smooth, InTangentY = -4, OutTangentY = 3
    };

    [Fact]
    public void FinalPositionsReplaceVacatedKeysAndPreserveIndependentAxesAndOtherOwners()
    {
        var filter = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Start = 1, Duration = 4, Curves = [new("gain", [new(.5, 3)])]
        };
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 2, 6)
        {
            Curves = [new("Position", [vector, vector with { Time = 1.5 }, vector with { Time = 4.5 }])],
            Effects = [filter]
        };
        var track = new Track(Guid.NewGuid(), "Host", TrackKind.Standard)
        {
            Clips = [clip], Curves = [new("Volume", [new(1, .8)])]
        };
        var sequence = new TimelineSequence { Tracks = [track] };
        KeyframeAddress[] chosen =
        [
            new(new(clip.Id, "Position"), .5), new(new(clip.Id, "Position"), 1.5),
            new(new(filter.Id, "gain"), .5), new(new(track.Id, "Volume"), 1)
        ];
        var copied = KeyframeBatch.Copy(sequence, chosen, 8);
        Assert.Equal([2.5, 3.5, 3.5, 1], copied.Select(item => item.Position));
        Assert.Same(sequence, KeyframeBatch.Move(sequence, chosen, 0, 8));
        var next = KeyframeBatch.Move(sequence, chosen, 1, 8);
        var moved = next.Tracks[0].Clips[0];
        Assert.Equal(clip.Start, moved.Start);
        Assert.Equal(clip.Duration, moved.Duration);
        Assert.Equal(vector with { Time = 1.5 }, moved.Curves[0].Keys[0]);
        Assert.Equal(vector with { Time = 2.5 }, moved.Curves[0].Keys[1]);
        Assert.Same(clip.Curves[0].Keys[2], moved.Curves[0].Keys[2]);
        Assert.Equal(1.5, moved.Effects[0].Curves[0].Keys[0].Time.TotalSeconds);
        Assert.Equal(2, next.Tracks[0].Curves[0].Keys[0].Time);

        var deleted = KeyframeBatch.Delete(sequence, chosen, 8);
        Assert.Single(deleted.Tracks[0].Clips[0].Curves[0].Keys);
        Assert.Empty(deleted.Tracks[0].Clips[0].Effects[0].Curves);
        Assert.Empty(deleted.Tracks[0].Curves);
        var pasted = KeyframeBatch.Paste(deleted, copied, 1.25, 8, out var addresses);
        Assert.Equal([2.75, 3.75, 3.75, 1.25], KeyframeBatch.Copy(pasted, addresses, 8).Select(item => item.Position));
        Assert.Equal(vector with { Time = .75 }, pasted.Tracks[0].Clips[0].Curves[0].Keys[0]);
    }

    [Fact]
    public void NestedLocksStaleKeysCollisionsAndOutOfRangeAbortTheWholeGroup()
    {
        var first = new Track(Guid.NewGuid(), "First", TrackKind.Standard)
        {
            Curves = [new("Volume", [new(1, .5)])]
        };
        var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Locked = true };
        var child = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 2, 4)
        {
            Curves = [new("Position", [vector, vector with { Time = 2 }])]
        };
        var other = new Track(Guid.NewGuid(), "Second", TrackKind.Standard) { ParentId = group.Id, Clips = [child] };
        var locked = new TimelineSequence { Tracks = [first, group, other] };
        var sequence = locked with { Tracks = [first, group with { Locked = false }, other] };
        KeyframeAddress[] keys = [new(new(first.Id, "Volume"), 1), new(new(child.Id, "Position"), .5)];
        Assert.Throws<InvalidOperationException>(() => KeyframeBatch.Move(locked, keys, 1, 10));
        Assert.Throws<InvalidOperationException>(() => KeyframeBatch.Delete(locked, keys, 10));
        Assert.Throws<InvalidOperationException>(() => KeyframeBatch.Move(sequence, keys, 1.5, 10));
        Assert.Throws<InvalidOperationException>(() => KeyframeBatch.Move(sequence, keys, -.75, 10));
        Assert.Throws<InvalidOperationException>(() => KeyframeBatch.Move(sequence, keys, 4, 10));
        Assert.Throws<InvalidOperationException>(() => KeyframeBatch.Delete(sequence,
            [keys[0], keys[1] with { LocalTime = .6 }], 10));
        Assert.Throws<InvalidOperationException>(() => KeyframeBatch.Paste(sequence,
            KeyframeBatch.Copy(sequence, keys, 10), 1, 10, out _));
        Assert.Same(vector, sequence.Tracks[2].Clips[0].Curves[0].Keys[0]);
        Assert.Equal(1, sequence.Tracks[0].Curves[0].Keys[0].Time);
    }
}
