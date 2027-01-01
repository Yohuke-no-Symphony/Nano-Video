using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class ComponentOrderTests
{
    [Fact]
    public void MixedOrderOnlyRearrangesPeersInTheSameExecutionStage()
    {
        var first = Effect(EffectRole.Graph);
        var local = Effect(EffectRole.VisualEffect);
        var last = Effect(EffectRole.MaterialEffect);
        var clip = Title() with { Mask = new(), Effects = [first, local, last] };
        var original = Scene(clip);
        var content = new ComponentOrderKey("Content", clip.Id);
        var mask = new ComponentOrderKey("Mask", clip.Id);
        Assert.Equal([content, mask, Key(last), Key(local), Key(first)], Keys(original));

        var mixed = ComponentOrder.Move(original, clip.Id, Key(local), content, false);
        Assert.Equal([Key(local), content, mask, Key(last), Key(first)], Keys(mixed));
        Assert.Same(clip.Effects, Current(mixed).Effects);
        Assert.Same(clip.Mask, Current(mixed).Mask);
        Assert.Same(mixed, ComponentOrder.Move(mixed, clip.Id, Key(local), content, false));
        var reordered = ComponentOrder.Move(mixed, clip.Id, Key(first), content, true);
        Assert.Equal([Key(local), content, Key(first), mask, Key(last)], Keys(reordered));
        Assert.Equal([last, local, first], Current(reordered).Effects);
        Assert.Equal([local, first, last], ComponentOrder.Effects(reordered.Tracks[0], Current(reordered), null));
        Assert.Same(first, Current(original).Effects[0]);
        Assert.Null(clip.InspectorOrder);

        var viaApi = TimelineProperties.ReorderEffect(reordered, clip.Id, first.Id, last.Id);
        Assert.Equal([Key(local), content, Key(last), mask, Key(first)], Keys(viaApi));
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.ReorderEffect(viaApi, clip.Id, local.Id, first.Id));
        var added = Effect(EffectRole.Graph);
        var attached = ClipComponents.Attach(reordered, clip.Id, added);
        Assert.Equal([Key(local), content, Key(added), Key(first), mask, Key(last)], Keys(attached));
        var removed = ClipComponents.Remove(attached, clip.Id, first.Id);
        Assert.Equal([Key(local), content, Key(added), mask, Key(last)], Keys(removed));
        Assert.Equal(Keys(removed), Current(removed).InspectorOrder);
        Assert.Null(Current(ClipComponents.Attach(original, clip.Id, added)).InspectorOrder);
    }

    [Fact]
    public void TrackScriptsUseForwardOrderWithIndependentEffectPositions()
    {
        var first = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid());
        var second = new ScriptComponent(Guid.NewGuid(), first.ScriptId);
        var third = new ScriptComponent(Guid.NewGuid(), first.ScriptId);
        var effect = Effect(EffectRole.Graph);
        var track = new Track(Guid.NewGuid(), "Group", TrackKind.Group)
        {
            Components = [first, second], Effects = [effect]
        };
        var original = new TimelineSequence { Tracks = [track] };
        var mixed = ComponentOrder.Move(original, track.Id, new("Script", second.Id), Key(effect), false);
        Assert.Equal([second, first], mixed.Tracks[0].Components);
        Assert.Same(track.Effects, mixed.Tracks[0].Effects);
        var added = ComponentEdits.Attach(mixed, track.Id, third);
        Assert.Equal([new("Script", second.Id), Key(effect), new("Script", first.Id), new("Script", third.Id)],
            ComponentOrder.List(added.Tracks[0], null));
        var viaApi = ComponentEdits.Reorder(added, track.Id, first.Id, second.Id);
        Assert.Equal([new("Script", first.Id), Key(effect), new("Script", second.Id), new("Script", third.Id)],
            ComponentOrder.List(viaApi.Tracks[0], null));
        var removed = ComponentEdits.Remove(viaApi, track.Id, first.Id);
        Assert.Equal([Key(effect), new("Script", second.Id), new("Script", third.Id)],
            ComponentOrder.List(removed.Tracks[0], null));
    }

    [Fact]
    public void CutAndGeneratorOnlyMoveInTheInspector()
    {
        var source = new EffectInstance(Guid.NewGuid(), Guid.NewGuid());
        var left = Title();
        var filter = Effect(EffectRole.Graph);
        var right = new Clip(Guid.NewGuid(), "Generated", ClipKind.Effect, 3, 4)
        {
            Generator = source, Effects = [filter]
        };
        var cut = new Transition(Guid.NewGuid(), left.Id, right.Id, 1, Effect(EffectRole.Graph));
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard)
        {
            Clips = [left, right], Transitions = [cut]
        };
        var scene = new TimelineSequence { Tracks = [track] };
        var moved = ComponentOrder.Move(scene, right.Id, Key(source), Key(cut.Effect), false);
        moved = ComponentOrder.Move(moved, right.Id, Key(cut.Effect), Key(filter), true);
        var updated = moved.Tracks[0].Clips[1];
        Assert.Same(source, updated.Generator);
        Assert.Same(right.Effects, updated.Effects);
        Assert.Same(cut, Assert.Single(moved.Tracks[0].Transitions));
        Assert.Equal([source, filter, cut.Effect], ComponentOrder.Effects(moved.Tracks[0], updated, cut));
    }

    [Fact]
    public void FixedOrForeignCardsAndInheritedLocksCannotChangeTheSequence()
    {
        var effect = Effect(EffectRole.Graph);
        var clip = Title() with { Effects = [effect] };
        var scene = Scene(clip);
        var group = new Track(Guid.NewGuid(), "Locked", TrackKind.Group) { Locked = true };
        var locked = scene with { Tracks = [group, scene.Tracks[0] with { ParentId = group.Id }] };
        var content = new ComponentOrderKey("Content", clip.Id);
        Assert.Throws<InvalidOperationException>(() =>
            ComponentOrder.Move(locked, clip.Id, Key(effect), content, false));
        Assert.Throws<InvalidOperationException>(() =>
            ComponentOrder.Move(scene, clip.Id, new("Transform", clip.Id), content, true));
        Assert.Throws<InvalidOperationException>(() =>
            ComponentOrder.Move(scene, clip.Id, Key(effect), new("Content", Guid.NewGuid()), false));
        Assert.Null(clip.InspectorOrder);
    }

    [Fact]
    public void PasteAndSplitRetainDisplayOrderWithNewIdentities()
    {
        var script = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid());
        var effect = Effect(EffectRole.Graph);
        var clip = Title() with { Mask = new(), Components = [script], Effects = [effect] };
        var mixed = ComponentOrder.Move(Scene(clip), clip.Id, new("Script", script.Id), new("Content", clip.Id), false);
        var track = mixed.Tracks[0];
        var pasted = TimelineEdit.Paste(mixed, [(track.Id, track.Clips)], [], 5);
        var split = TimelineEdit.Split(mixed, clip.Id, 2);
        foreach (var result in new[] { pasted, split })
        {
            var copied = result.Tracks[0].Clips[1];
            Assert.NotEqual(clip.Id, copied.Id);
            Assert.NotEqual(script.Id, copied.Components[0].Id);
            Assert.NotEqual(effect.Id, copied.Effects[0].Id);
            Assert.Equal([new("Script", copied.Components[0].Id), new("Content", copied.Id),
                new("Mask", copied.Id), Key(copied.Effects[0])], copied.InspectorOrder!);
            Assert.Equal(copied.InspectorOrder, ComponentOrder.List(result.Tracks[0], copied));
        }
    }

    private static ComponentOrderKey Key(EffectInstance effect) => new("Effect", effect.Id);

    private static EffectInstance Effect(EffectRole role) => ComponentCatalog.Get(role).Create(Guid.NewGuid());

    private static Clip Title() => new(Guid.NewGuid(), "Title", ClipKind.Text, 0, 4) { Text = new("Title") };

    private static TimelineSequence Scene(Clip clip) => new()
    {
        Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }]
    };

    private static Clip Current(TimelineSequence sequence) => sequence.Tracks[0].Clips[0];

    private static ComponentOrderKey[] Keys(TimelineSequence sequence) => ComponentOrder.List(sequence.Tracks[0], Current(sequence));
}
