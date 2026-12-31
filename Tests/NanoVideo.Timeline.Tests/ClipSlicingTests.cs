using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class ClipSlicingTests
{
    private readonly Clip original = new(Guid.NewGuid(), "节目", ClipKind.Video, 1, 10)
    {
        SourceIn = 2, SourceDuration = 24, Speed = 2, FadeIn = 4, FadeOut = 2,
        Curves = [new(nameof(ClipTransform.X), [new(0, 10) { Interpolation = InterpolationKind.Smooth }, new(10, 20)])],
        Effects =
        [
            new(Guid.NewGuid(), Guid.NewGuid())
            {
                Start = 1, Duration = 8, Curves = [new("Blend", [new(0, 0), new(8, 1)])]
            }
        ]
    };

    private readonly Track track = new(Guid.NewGuid(), "行", TrackKind.Standard);
    private TimelineSequence Sequence => new() { Tracks = [track with { Clips = [original] }] };

    [Fact]
    public void PastingAcrossTimelinesCreatesOneIndependentControlEvenWhenItsNameIsTaken()
    {
        var clip = new Clip(Guid.NewGuid(), "Transition", ClipKind.Shape, 0, 1) { Shape = new() };
        var second = clip with { Id = Guid.NewGuid(), Start = 1 };
        var variable = new TimelineVariable(Guid.NewGuid(), "Fade", BlackboardKind.Number, new() { Value = .3 });
        var source = new TimelineBlackboard
        {
            Variables = [variable, variable with { Id = Guid.NewGuid(), Name = "Unused" }],
            Bindings = [new(variable.Id, new(new(clip.Id, "Opacity"))), new(variable.Id, new(new(second.Id, "Opacity")))]
        };
        var target = new Track(Guid.NewGuid(), "Parent", TrackKind.Standard);
        var destination = new TimelineSequence
        {
            Tracks = [target], Blackboard = new() { Variables = [variable with { Id = Guid.NewGuid(), DefaultValue = new() { Value = 1 } }] }
        };
        var pasted = TimelineEdit.Paste(destination, [(target.Id, [clip, second])], [], 0, out var ids, clipboard: source);
        var board = pasted.Blackboard;
        Assert.Equal(2, board.Variables.Length);
        var copy = board.Variables[1];
        Assert.Equal("Fade 2", copy.Name);
        Assert.NotEqual(variable.Id, copy.Id);
        Assert.Equal(.3, copy.DefaultValue.Value?.X);
        Assert.All(ids, id => Assert.Equal(copy.Id, board.Bound(new(id, "Opacity"))?.Id));
    }

    [Fact]
    public void SplittingPastingAndDeletingKeepOnlySurvivingBoardTargets()
    {
        var clip = new Clip(Guid.NewGuid(), "Overlay", ClipKind.Shape, 0, 2) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Video", TrackKind.Standard) { Clips = [clip] };
        var variable = new TimelineVariable(Guid.NewGuid(), "Amount", BlackboardKind.Number, new() { Value = .5 });
        var sequence = new TimelineSequence
        {
            Tracks = [track],
            Blackboard = new() { Variables = [variable], Bindings = [new(variable.Id, new(new(clip.Id, "Opacity")))] }
        };
        var split = TimelineEdit.Split(sequence, clip.Id, 1);
        var pasted = TimelineEdit.Paste(split, track.Id, split.Tracks[0].Clips, 2);
        Assert.Equal(4, pasted.Blackboard.Bindings.Length);
        Assert.All(pasted.Tracks[0].Clips, c => Assert.Equal(variable, pasted.Blackboard.Bound(new(c.Id, "Opacity"))));
        var removed = TimelineEdit.Delete(pasted, [clip.Id]);
        Assert.Null(removed.Blackboard.Bound(new(clip.Id, "Opacity")));
        Assert.Equal(3, removed.Blackboard.Bindings.Length);
    }

    [Fact]
    public void SplitAndOverwriteKeepMediaTimeFadeWindowAndCurves()
    {
        var sequence = Sequence;
        var divided = TimelineEdit.Split(sequence, original.Id, 4);
        var right = divided.Tracks[0].Clips[1];
        Assert.Equal(4, divided.Tracks[0].Clips[0].End);
        Assert.Equal(4, right.Start);
        Assert.Equal(3, right.LocalOffset);
        Assert.Equal(10, right.LocalDuration);
        Assert.Equal(4, right.FadeIn);
        Assert.Equal(2, right.FadeOut);
        Assert.NotEqual(original.Id, right.Id);
        Assert.NotEqual(original.Effects[0].Id, right.Effects[0].Id);
        Assert.Equal(original.SourceTime(5), right.SourceTime(5));
        Assert.Equal(original.Curves[0].Evaluate(4), right.Curves[0].Evaluate(1));
        Assert.Equal(original.Effects[0].Curves[0].Evaluate(3), right.Effects[0].Curves[0].Evaluate(1));
        var insert = new Clip(Guid.NewGuid(), "插播", ClipKind.Text, 5, 2);
        var updated = TimelineEdit.Insert(divided, track.Id, insert, overwrite: true);
        var parts = updated.Tracks[0].Clips;
        Assert.Equal([1d, 4d, 5d, 7d], parts.Select(c => c.Start));
        Assert.Equal([4d, 5d, 7d, 11d], parts.Select(c => c.End));
        Assert.Equal(6, parts[3].LocalOffset);
        Assert.Equal(10, parts[3].LocalDuration);
        Assert.Equal(original.SourceTime(8), parts[3].SourceTime(8));
        Assert.Equal(original.Effects[0].Curves[0].Evaluate(6), parts[3].Effects[0].Curves[0].Evaluate(1));
        Assert.Equal(4, parts.Select(c => c.Id).Distinct().Count());
        Assert.Equal(3, parts.SelectMany(c => c.Effects).Select(e => e.Id).Distinct().Count());
        Assert.Same(original, Assert.Single(sequence.Tracks[0].Clips));
    }

    [Fact]
    public void OverwriteSplitsOnlyTheOccupiedIslandsWithoutMovingUnselectedClips()
    {
        var added = new Clip(Guid.NewGuid(), "文字", ClipKind.Text, 0, 1);
        var later = new Clip(Guid.NewGuid(), "图形", ClipKind.Shape, 3, 2);
        var sequence = Sequence;
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Paste(sequence, track.Id, [added, later], 2));
        var result = TimelineEdit.Paste(sequence, track.Id, [added, later], 2, overwrite: true);
        Assert.Equal([1d, 2d, 3d, 5d, 7d], result.Tracks[0].Clips.Select(c => c.Start));
        Assert.Equal([2d, 3d, 5d, 7d, 11d], result.Tracks[0].Clips.Select(c => c.End));
        Assert.Equal(original.SourceTime(3), result.Tracks[0].Clips[2].SourceIn);
        Assert.Equal(original.SourceTime(7), result.Tracks[0].Clips[4].SourceIn);
        Assert.Equal(3, result.Tracks[0].Clips.Count(c => c.Kind == ClipKind.Video));
    }

    [Fact]
    public void TransitionsStayWithTheirCorrectFragmentsAndCannotBePartiallyDestroyed()
    {
        var second = new Clip(Guid.NewGuid(), "后段", ClipKind.Image, 11, 3);
        var initial = TimelineEdit.Insert(Sequence, track.Id, second);
        var sequence = TimelineEdit.SetTransition(initial, original.Id, second.Id, 1, new(Guid.NewGuid(), Guid.NewGuid()));
        var divided = TimelineEdit.Split(sequence, original.Id, 4);
        var row = divided.Tracks[0];
        Assert.Equal(row.Clips[1].Id, Assert.Single(row.Transitions).LeftId);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Split(divided, second.Id, 10.5));
        var insert = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 10.5, 1);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Insert(divided, track.Id, insert, overwrite: true));
        var removed = TimelineEdit.Insert(divided, track.Id, insert with { Start = 10 }, overwrite: true);
        Assert.Empty(removed.Tracks[0].Transitions);
        Assert.Equal([1d, 4d, 10d, 11d], removed.Tracks[0].Clips.Select(c => c.Start));
    }

    [Fact]
    public void SplitBindingsSurviveReopenMoveCrossRowAndIndependentCopy()
    {
        var marker = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Bindings = new() { ["Audio"] = original.Id }
        };
        var drawing = new Clip(Guid.NewGuid(), "波形", ClipKind.Effect, 0, 15) { Generator = marker };
        var wave = new Track(Guid.NewGuid(), "波形", TrackKind.Standard) { Clips = [drawing] };
        var sound = new Track(Guid.NewGuid(), "原声", TrackKind.Standard);
        var initial = new TimelineSequence { Tracks = [.. Sequence.Tracks, wave, sound] };
        var split = TimelineEdit.Split(initial, original.Id, 6);
        var right = split.Tracks[0].Clips[1];
        var saved = System.Text.Json.JsonSerializer.Serialize(split);
        var reopened = System.Text.Json.JsonSerializer.Deserialize<TimelineSequence>(saved)!;
        var moved = TimelineEdit.Move(reopened, right.Id, sound.Id, 2);
        var generator = moved.Tracks[1].Clips[0].Generator!;
        Assert.Equal([original.Id, right.Id], generator.Sources("Audio"));
        var copies = TimelineEdit.Paste(moved, moved.Tracks.Select(t => (t.Id, t.Clips)), [], 20);
        var cloned = copies.Tracks[1].Clips[1].Generator!;
        Assert.Equal([copies.Tracks[0].Clips[1].Id, copies.Tracks[2].Clips[1].Id], cloned.Sources("Audio"));
        var deleted = TimelineEdit.Delete(copies, [original.Id]);
        Assert.Equal([right.Id], deleted.Tracks[1].Clips[0].Generator!.Sources("Audio"));
        Assert.Equal(cloned.Sources("Audio"), deleted.Tracks[1].Clips[1].Generator!.Sources("Audio"));
    }

    [Fact]
    public void OneDropCanReplaceACompleteTransitionWithTwoAdjacentClips()
    {
        var second = new Clip(Guid.NewGuid(), "后段", ClipKind.Image, 11, 4);
        var initial = TimelineEdit.Insert(Sequence, track.Id, second);
        var sequence = TimelineEdit.SetTransition(initial, original.Id, second.Id, 2, new(Guid.NewGuid(), Guid.NewGuid()));
        var title = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 9, 1);
        var author = new Clip(Guid.NewGuid(), "作者", ClipKind.Text, 10, 1);
        var result = TimelineEdit.InsertRange(sequence, track.Id, [title, author], overwrite: true);
        Assert.Empty(result.Tracks[0].Transitions);
        Assert.Equal([1d, 9d, 10d, 11d], result.Tracks[0].Clips.Select(c => c.Start));
        Assert.Equal([9d, 10d, 11d, 13d], result.Tracks[0].Clips.Select(c => c.End));
    }

    [Fact]
    public void DraggingAnEdgeOnlyTrimsNeighboursWhenOverwriteIsEnabled()
    {
        var before = new Clip(Guid.NewGuid(), "片前", ClipKind.Image, 0, 1);
        var sequence = TimelineEdit.Insert(Sequence, track.Id, before);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Resize(sequence, before.Id, 0, 3));
        var extended = TimelineEdit.Resize(sequence, before.Id, 0, 3, overwrite: true);
        Assert.Equal(3, extended.Tracks[0].Clips[1].Start);
        Assert.Equal(6, extended.Tracks[0].Clips[1].SourceIn);
        Assert.Equal(11, extended.Tracks[0].Clips[1].End);
    }

    [Fact]
    public void ConflictOnOneDestinationRejectsTheEntireMove()
    {
        var source = new Clip(Guid.NewGuid(), "源", ClipKind.Midi, 0, 1);
        var other = new Track(Guid.NewGuid(), "另一行", TrackKind.Standard) { Clips = [source, original] };
        var title = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 1);
        var sequence = new TimelineSequence { Tracks = [track with { Clips = [title] }, other] };
        var ids = new Dictionary<Guid, Guid> { [title.Id] = track.Id, [source.Id] = other.Id };
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Move(sequence, ids, 1));
        Assert.Equal(0, sequence.Tracks[0].Clips[0].Start);
        Assert.Equal(0, sequence.Tracks[1].Clips[0].Start);
        var overwritten = TimelineEdit.Move(sequence, ids, 1, overwrite: true);
        Assert.Equal(1, overwritten.Tracks[0].Clips[0].Start);
        Assert.Equal(1, overwritten.Tracks[1].Clips[0].Start);
        Assert.Equal(2, overwritten.Tracks[1].Clips[1].Start);
        Assert.Equal(4, overwritten.Tracks[1].Clips[1].SourceIn);
    }
}
