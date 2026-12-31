using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class TimelineBlackboardTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RigInputsProtectOnlyTheirOwnTimelinesVariableIncludingWhileSuspended(bool suspended)
    {
        var variable = new TimelineVariable(Guid.NewGuid(), "Gate", BlackboardKind.Enum, new() { Value = 1 })
        {
            Choices = ["Off", "On"]
        };
        var parameter = Guid.NewGuid();
        var rig = new RigInstance(Guid.NewGuid())
        {
            AnimationId = Guid.NewGuid(),
            Parameters = [new(parameter, RigParameterSource.Blackboard) { SourceId = variable.Id }]
        };
        var clip = new Clip(Guid.NewGuid(), "Actor", suspended ? ClipKind.Empty : ClipKind.Rig, 0, 2)
        {
            Rig = suspended ? null : rig,
            SuspendedRigs = suspended ? [new(rig, 0, 1, [], [], [])] : null
        };
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Actors", TrackKind.Standard) { Clips = [clip] }],
            Blackboard = new() { Variables = [variable] }
        };
        var document = ProjectDocument.CreateDefault("Main") with { Sequence = sequence };
        var use = Assert.Single(TimelineBlackboardEditor.RigUses(sequence, variable.Id));
        Assert.Equal(parameter, use.ParameterId);
        Assert.Same(clip, use.Clip);
        Assert.Equal(suspended, use.Saved is not null);
        Assert.Throws<InvalidOperationException>(() => TimelineBlackboardEditor.Remove(document, variable.Id));
        Assert.Throws<InvalidOperationException>(() => TimelineBlackboardEditor.Update(document,
            variable with { Kind = BlackboardKind.Boolean, Choices = [] }));
        Assert.Throws<InvalidOperationException>(() => TimelineBlackboardEditor.Update(document,
            variable with { Choices = ["On", "Off"] }));
        var local = TimelineBlackboardEditor.Update(document, variable with { Name = "Local", IsPublic = false });
        Assert.False(Assert.Single(local.Blackboard.Variables).IsPublic);

        var other = new TimelineDocument(Guid.NewGuid(), "Other", "", 64, 64, new(30)) { Sequence = sequence };
        var component = rig with { Parameters = [new(parameter, RigParameterSource.Component) { SourceId = variable.Id, Output = "x" }] };
        var independent = document with
        {
            Timelines = [other],
            Sequence = sequence with
            {
                Tracks = [sequence.Tracks[0] with { Clips = [clip with { Kind = ClipKind.Rig, Rig = component, SuspendedRigs = null }] }]
            }
        };
        Assert.Empty(TimelineBlackboardEditor.Remove(independent, variable.Id).Blackboard.Variables);
    }

    [Fact]
    public void SharedBindingShadowsAuthoredStateAndRestoresItWhenUnbound()
    {
        const string key = "Opacity";
        var first = new Clip(Guid.NewGuid(), "First", ClipKind.Shape, 0, 1)
        {
            Shape = new(), Transform = new() { Opacity = .75 },
            Curves = [new(key, [new(0, .2), new(1, .4)])],
            Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .2 }] }
        };
        var second = first with { Id = Guid.NewGuid(), Start = 1 };
        var doc = ProjectDocument.CreateDefault("Overlay") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [first, second] }] }
        };
        var address = new CompositionAddress(new(first.Id, key));
        var field = CompositionProperties.Fields(doc, filter: [address]).Single();
        var variable = TimelineBlackboardEditor.Create(field, "Fade") with { DefaultValue = new() { Value = .6 } };
        doc = doc with { Sequence = TimelineBlackboardEditor.Add(doc, variable) };
        doc = doc with { Sequence = TimelineBlackboardEditor.Bind(doc, variable.Id, address) };
        doc = doc with { Sequence = TimelineBlackboardEditor.Bind(doc, variable.Id, new(new(second.Id, key))) };
        Assert.All(BlackboardResolver.Apply(doc).Sequence.Tracks[0].Clips, clip =>
        {
            Assert.Equal(.6, clip.Transform.Opacity);
            Assert.Empty(clip.Curves);
            Assert.Empty(clip.Drivers);
        });
        Assert.Throws<InvalidOperationException>(() => TimelineBlackboardEditor.Remove(doc, variable.Id));
        Assert.Throws<InvalidDataException>(() => TimelineBlackboardEditor.Bind(doc, variable.Id, new(new(first.Id, "Fill"))));
        doc = doc with { Sequence = TimelineBlackboardEditor.Unbind(doc, address) };
        var restored = BlackboardResolver.Apply(doc).Sequence.Tracks[0].Clips[0];
        Assert.Equal(first.Transform, restored.Transform);
        Assert.Equal(first.Curves, restored.Curves);
        Assert.Equal(first.Drivers, restored.Drivers);
        Assert.Equal(.6, BlackboardResolver.Apply(doc).Sequence.Tracks[0].Clips[1].Transform.Opacity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TimelineCopiesRemapLocalBindingsAndRetainValuesAfterSaving(bool linked)
    {
        var shape = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 1) { Shape = new() };
        var input = new TimelineVariable(Guid.NewGuid(), "Opacity", BlackboardKind.Number, new() { Value = .2 });
        var child = new TimelineDocument(Guid.NewGuid(), "Overlay", "", 64, 64, new(30))
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Source", TrackKind.Standard) { Clips = [shape] }],
                Blackboard = new() { Variables = [input], Bindings = [new(input.Id, new(new(shape.Id, "Opacity")))] }
            }
        };
        var key = TimelineBlackboard.Key(input.Id);
        var clip = new Clip(Guid.NewGuid(), "Embedded", ClipKind.Composition, 0, 1)
        {
            CompositionId = child.Id, BlackboardInputs = new() { [input.Id] = new() { Value = .3 } },
            Curves = [new(key, [new(0, .8)])],
            Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .7 }] }
        };
        var control = input with { Id = Guid.NewGuid(), Name = "Master", DefaultValue = new() { Value = .5 } };
        var main = child with
        {
            Id = Guid.NewGuid(), Name = "Parent",
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Parent", TrackKind.Standard) { Clips = [clip] }],
                Blackboard = new() { Variables = [control], Bindings = [new(control.Id, new(new(clip.Id, key)))] }
            }
        };
        var doc = new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, child], Sequence = main.Sequence
        };
        var copy = TimelineFiles.Create(doc, "Copy", doc.TimelineId, linked: linked);
        var directory = Directory.CreateTempSubdirectory("nv-board-");
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, copy);
            var result = ProjectStore.Open(file.Path).Document;
            var board = result.Sequence.Blackboard;
            var variable = Assert.Single(board.Variables);
            Assert.NotEqual(control.Id, variable.Id);
            var instance = result.Sequence.Tracks[0].Clips[0];
            var source = result.Timelines.Single(t => t.Id == instance.CompositionId);
            var target = Assert.Single(source.Sequence.Blackboard.Variables);
            Assert.Equal(linked, target.Id == input.Id);
            var remapped = TimelineBlackboard.Key(target.Id);
            Assert.Equal(variable.Id, board.Bound(new(instance.Id, remapped))?.Id);
            Assert.Equal(.3, instance.BlackboardInputs[target.Id].Value?.X);
            Assert.Equal(remapped, Assert.Single(instance.Curves).Property);
            Assert.True(instance.Drivers.ContainsKey(remapped));
            var resolved = BlackboardResolver.Apply(result);
            var embedded = CompositionGraph.Resolve(resolved, resolved.Sequence.Tracks[0].Clips[0]);
            Assert.Equal(.5, embedded.Sequence.Tracks[0].Clips[0].Transform.Opacity);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
