using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class ShortSourceTimelineTests
{
    [Fact]
    public void ReplacementSuspendsOnlyInputStateAndRestoresTheMatchingSource()
    {
        var variable = new TimelineVariable(Guid.NewGuid(), "Speed", BlackboardKind.Number, new() { Value = .6 });
        var id = Guid.NewGuid();
        var key = TimelineBlackboard.Key(id);
        var clip = new Clip(Guid.NewGuid(), "Overlay", ClipKind.Composition, 0, 2)
        {
            CompositionId = Guid.NewGuid(), BlackboardInputs = new() { [id] = new() { Value = .4 } },
            Curves = [new("Opacity", [new(0, .1)]), new(key, [new(0, .5)])],
            Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Add)] }
        };
        var timeline = Sequence(clip) with
        {
            Blackboard = new() { Variables = [variable], Bindings = [new(variable.Id, new(new(clip.Id, key)))] }
        };
        var replaced = ClipComponents.ReplaceContent(timeline, clip.Id, new CompositionContent { CompositionId = Guid.NewGuid() });
        var other = ClipComponents.GetClip(replaced, clip.Id);
        Assert.Empty(other.BlackboardInputs);
        Assert.Empty(other.Drivers);
        Assert.Empty(replaced.Blackboard.Bindings);
        Assert.Equal("Opacity", Assert.Single(other.Curves).Property);
        Assert.True(Assert.Single(other.SuspendedOverrides!).IsInput);
        var back = ClipComponents.ReplaceContent(replaced, clip.Id, new CompositionContent { CompositionId = clip.CompositionId });
        var restored = ClipComponents.GetClip(back, clip.Id);
        Assert.Null(restored.SuspendedOverrides);
        Assert.Equal(clip.BlackboardInputs, restored.BlackboardInputs);
        Assert.Equal(clip.Curves, restored.Curves);
        Assert.Equal(clip.Drivers, restored.Drivers);
        Assert.Equal(timeline.Blackboard.Bindings, back.Blackboard.Bindings);
    }

    [Fact]
    public void ReplacingTrimmedVideoPreservesValidTimingAndOnlyExtendsTheShortReplacement()
    {
        var clip = new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, 4)
        {
            AssetId = Guid.NewGuid(), SourceIn = 1, Speed = 2, SourceDuration = 9
        };
        var original = Sequence(clip);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Resize(original, clip.Id, 0, 5));
        var next = ClipComponents.ReplaceContent(original, clip.Id, new MovieContent { AssetId = Guid.NewGuid() },
            sourceDuration: 5);
        var replacement = ClipComponents.GetClip(next, clip.Id);
        Assert.Equal(clip.SourceIn, replacement.SourceIn);
        Assert.Equal(clip.Speed, replacement.Speed);
        Assert.Equal(clip.Duration, replacement.Duration);
        Assert.Equal(5, replacement.SourceDuration);
        Assert.True(replacement.ExtendSource);

        var split = TimelineEdit.Split(next, clip.Id, 2).Tracks.Single().Clips;
        Assert.False(split[0].ExtendSource);
        Assert.True(split[1].ExtendSource);
        Assert.Equal(5, split[1].SourceIn);
        var detached = TimelineEdit.DetachAudio(next, clip.Id);
        var audio = Assert.Single(detached.Tracks.SelectMany(t => t.Clips), item => item.Kind == ClipKind.Audio);
        Assert.True(audio.ExtendSource);
        Assert.Equal(5, audio.SourceDuration);
        var trimmed = TimelineEdit.Resize(next, clip.Id, 0, 2);
        Assert.False(ClipComponents.GetClip(trimmed, clip.Id).ExtendSource);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Resize(trimmed, clip.Id, 0, 3));

        var reset = ClipComponents.ReplaceContent(next, clip.Id, new MovieContent { AssetId = Guid.NewGuid() },
            sourceDuration: .5);
        var changed = ClipComponents.GetClip(reset, clip.Id);
        Assert.Equal(0, changed.SourceIn);
        Assert.Equal(1, changed.Speed);
        Assert.Equal(.5, changed.SourceDuration);
        Assert.True(changed.ExtendSource);
        Assert.False(ClipComponents.GetClip(ClipComponents.ReplaceContent(reset, clip.Id, null), clip.Id).ExtendSource);
    }

    [Fact]
    public void CompositionOverridesBelongOnlyToTheOriginalSource()
    {
        var clip = new Clip(Guid.NewGuid(), "Composition", ClipKind.Composition, 0, 1)
        {
            CompositionId = Guid.NewGuid(), TextOverrides = new() { [Guid.NewGuid()] = "Title" },
            ImageOverrides = new() { [Guid.NewGuid()] = Guid.NewGuid() }
        };
        var next = ClipComponents.ReplaceContent(Sequence(clip), clip.Id, new CompositionContent
        {
            CompositionId = Guid.NewGuid()
        }, sourceDuration: 2);
        var replacement = ClipComponents.GetClip(next, clip.Id);
        Assert.Empty(replacement.TextOverrides);
        Assert.Empty(replacement.ImageOverrides);
        Assert.Single(clip.TextOverrides);
        Assert.Single(clip.ImageOverrides);
        var saved = replacement.SuspendedOverrides!;
        Assert.Equal(2, saved.Length);
        var text = saved.Single(item => item.Edit.Text is not null);
        Assert.Equal(clip.CompositionId, text.CompositionId);
        Assert.Throws<InvalidOperationException>(() => ClipComponents.RestoreOverride(next, clip.Id, text.Edit.Id));

        var empty = ClipComponents.ReplaceContent(next, clip.Id, null);
        var back = ClipComponents.ReplaceContent(empty, clip.Id, new CompositionContent { CompositionId = clip.CompositionId });
        Assert.Empty(ClipComponents.GetClip(back, clip.Id).TextOverrides);
        var restored = ClipComponents.RestoreOverride(back, clip.Id, text.Edit.Id);
        Assert.Equal(clip.TextOverrides, ClipComponents.GetClip(restored, clip.Id).TextOverrides);
        Assert.Single(ClipComponents.GetClip(restored, clip.Id).SuspendedOverrides!);
        var image = saved.Single(item => item.Edit.AssetId.HasValue);
        var complete = ClipComponents.RestoreOverride(restored, clip.Id, image.Edit.Id);
        Assert.Equal(clip.ImageOverrides, ClipComponents.GetClip(complete, clip.Id).ImageOverrides);
        Assert.Null(ClipComponents.GetClip(complete, clip.Id).SuspendedOverrides);
    }

    [Fact]
    public void RebindingAnOverrideIsExplicitAndNeverReplacesANewerValue()
    {
        var address = new CompositionAddress(new(Guid.NewGuid(), "Position"), Guid.NewGuid());
        var edit = new CompositionOverride(address)
        {
            Offset = new(2, 3), Keys = [new(0, new Vector2(7, 8))],
            LocalDrivers = [new(Guid.NewGuid(), DriverOperation.Add) { Value = new(5, 4) }]
        };
        var clip = new Clip(Guid.NewGuid(), "Instance", ClipKind.Composition, 0, 1)
        {
            CompositionId = Guid.NewGuid(), PropertyOverrides = [edit]
        };
        var other = ClipComponents.ReplaceContent(Sequence(clip), clip.Id, new CompositionContent { CompositionId = Guid.NewGuid() });
        var target = new CompositionAddress(new(Guid.NewGuid(), "Position"), Guid.NewGuid());
        var conflict = TimelineProperties.ChangeClip(other, clip.Id, c => c with
        {
            PropertyOverrides = [new(target) { Value = new(0, 0) }]
        });
        Assert.Throws<InvalidOperationException>(() => ClipComponents.RestoreOverride(conflict, clip.Id, edit.Id, target));
        var pasted = TimelineEdit.Paste(other, other.Tracks[0].Id, [ClipComponents.GetClip(other, clip.Id)], 1);
        var copy = pasted.Tracks[0].Clips.Single(c => c.Id != clip.Id);
        var copyEdit = Assert.Single(copy.SuspendedOverrides!).Edit;
        Assert.NotEqual(edit.Id, copyEdit.Id);
        Assert.NotEqual(edit.LocalDrivers[0].Id, copyEdit.LocalDrivers[0].Id);
        var rebound = ClipComponents.RestoreOverride(other, clip.Id, edit.Id, target);
        var result = Assert.Single(ClipComponents.GetClip(rebound, clip.Id).PropertyOverrides);
        Assert.Equal(target, result.Address);
        Assert.Equal(edit with { Address = target }, result);
        var discarded = ClipComponents.DiscardOverride(other, clip.Id, edit.Id);
        Assert.Null(ClipComponents.GetClip(discarded, clip.Id).SuspendedOverrides);
    }

    [Fact]
    public void ReplacingTheSameSourceKeepsGeneratorInputsAndRichText()
    {
        var text = new TextLayer("before") { StyleId = Guid.NewGuid(), FontSize = 53 };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = text };
        var title = ClipComponents.ReplaceContent(Sequence(clip), clip.Id, new TextContent { Text = new("after") });
        Assert.Equal(text with { Content = "after" }, ClipComponents.GetClip(title, clip.Id).Text);
        var generator = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Bindings = new() { [Guid.NewGuid().ToString("N")] = Guid.NewGuid() }
        };
        var effect = ClipComponents.ReplaceContent(title, clip.Id, new GeneratorContent { Generator = generator });
        var assigned = ClipComponents.ReplaceContent(effect, clip.Id, new GeneratorContent
        {
            Generator = new(Guid.NewGuid(), generator.GraphId)
        });
        Assert.Same(generator, ClipComponents.GetClip(assigned, clip.Id).Generator);
    }

    private static TimelineSequence Sequence(Clip clip) => new()
    {
        Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }]
    };
}
