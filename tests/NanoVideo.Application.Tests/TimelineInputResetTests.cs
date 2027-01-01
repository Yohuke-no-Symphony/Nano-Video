using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class TimelineInputResetTests
{
    [Fact]
    public void ResetOnlyRemovesTheSelectedCompositionInputsAndTheirAutomation()
    {
        var variable = new TimelineVariable(Guid.NewGuid(), "Amount", BlackboardKind.Number, new() { Value = .1 });
        var source = new TimelineVariable(Guid.NewGuid(), "Control", BlackboardKind.Number, new() { Value = .5 });
        var key = TimelineBlackboard.Key(variable.Id);
        const string OPACITY = nameof(ClipTransform.Opacity);
        var original = new AnimationCurve(OPACITY, [new(0, 0), new(1, 1)]);
        var input = original with { Property = key };
        var child = TimelineFiles.Prepare(new("", ProjectDocument.CreateDefault("Child"))).Document with
        {
            Sequence = new() { Blackboard = new() { Variables = [variable] } }
        };
        var clip = new Clip(Guid.NewGuid(), "Child", ClipKind.Composition, 0, 2)
        {
            CompositionId = child.TimelineId, BlackboardInputs = new() { [variable.Id] = new() { Value = .7 } },
            Curves = [original, input], Drivers = new()
            {
                [key] = [new(Guid.NewGuid(), DriverOperation.Add)],
                [OPACITY] = [new(Guid.NewGuid(), DriverOperation.Add)]
            },
            Bakes = new()
            {
                [key] = [new(new(0, 1), [input])],
                [OPACITY] = [new(new(0, 1), [original])]
            }
        };
        var sibling = clip with { Id = Guid.NewGuid(), Start = 2 };
        var track = new Track(Guid.NewGuid(), "Overlay", TrackKind.Standard) { Clips = [clip, sibling] };
        var target = new TimelineVariableBinding(source.Id, new(new(clip.Id, key)));
        var keep = new TimelineVariableBinding(source.Id, new(new(clip.Id, OPACITY)));
        var shared = new TimelineVariableBinding(source.Id, new(new(sibling.Id, key)));
        var parent = TimelineFiles.Create(child, "Parent") with
        {
            Sequence = new()
            {
                Tracks = [track],
                Blackboard = new() { Variables = [source], Bindings = [target, keep, shared] }
            }
        };
        Assert.True(TimelineBlackboardEditor.HasInputOverrides(parent.Sequence, clip));
        var result = TimelineBlackboardEditor.ResetInputs(parent, clip.Id);
        var reset = result.Tracks[0].Clips[0];
        Assert.False(TimelineBlackboardEditor.HasInputOverrides(result, reset));
        Assert.Same(result, TimelineBlackboardEditor.ResetInputs(parent with { Sequence = result }, clip.Id));
        Assert.Same(original, Assert.Single(reset.Curves));
        Assert.Same(clip.Drivers[OPACITY], Assert.Single(reset.Drivers).Value);
        Assert.Same(clip.Bakes[OPACITY], Assert.Single(reset.Bakes).Value);
        Assert.Same(sibling, result.Tracks[0].Clips[1]);
        Assert.Same(clip.ComponentStack, reset.ComponentStack);
        Assert.Equal([keep, shared], result.Blackboard.Bindings);
        Assert.Single(clip.BlackboardInputs);
        var locked = parent with { Sequence = parent.Sequence with { Tracks = [track with { Locked = true }] } };
        Assert.Throws<InvalidOperationException>(() => TimelineBlackboardEditor.ResetInputs(locked, clip.Id));
    }
}
