using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Tests;

public sealed class ClipBindingsTests
{
    [Fact]
    public void SplitExtendsExistingBindingsOnlyAndDeletingAnEarlierPiecePreservesTheOthers()
    {
        var left = Guid.NewGuid();
        var right = Guid.NewGuid();
        var tail = Guid.NewGuid();
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Bindings = new() { ["old"] = left }
        };
        var track = new Track(Guid.NewGuid(), "目标", TrackKind.Standard) { Effects = [effect] };
        var original = new TimelineSequence { Tracks = [track] };
        var split = ClipBindings.Split(original, left, right);
        var after = split.Tracks[0].Effects[0].Bind("new", left);
        var second = ClipBindings.Split(new() { Tracks = [track with { Effects = [after] }] }, right, tail);
        Assert.Equal([left, right, tail], second.Tracks[0].Effects[0].Sources("old"));
        Assert.Equal([left], second.Tracks[0].Effects[0].Sources("new"));
        Assert.Equal([left], effect.Sources("old"));
        var removed = ClipBindings.Remove(second, [left]);
        var retained = removed.Tracks[0].Effects[0];
        Assert.Equal([right, tail], retained.Sources("old"));
        Assert.Empty(retained.Sources("new", Guid.NewGuid()));
        Assert.Equal([tail], retained.Bind("old", tail).Sources("old"));
    }

    [Fact]
    public void DuplicateRemapsSelectedClipIdsWithoutExpandingTheOriginalBinding()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var copy = Guid.NewGuid();
        var other = Guid.NewGuid();
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Bindings = new() { ["input"] = a, ["asset"] = other },
            AdditionalBindings = new() { ["input"] = [b] }
        };
        var cloned = ClipBindings.Remap(effect, new Dictionary<Guid, Guid> { [b] = copy });
        Assert.Equal([a, b], effect.Sources("input"));
        Assert.Equal([a, copy], cloned.Sources("input"));
        Assert.Equal([other], cloned.Sources("asset"));
        Assert.NotSame(effect.AdditionalBindings["input"], cloned.AdditionalBindings["input"]);
    }
}
