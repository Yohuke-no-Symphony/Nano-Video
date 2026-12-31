using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigAnimatorParameterReferenceTests
{
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InstanceBindingProtectsParameterUntilRemovedWithoutRebuildingPreview(bool otherTimeline, bool suspended)
    {
        var rig = new RigAsset(Guid.NewGuid(), 320, 180) { Bones = [new(Guid.NewGuid(), "Root", default, 10)] };
        var motion = new RigAnimation(Guid.NewGuid(), rig.Id, 2, []);
        var parameter = new RigParameter(Guid.NewGuid(), "Speed", RigParameterKind.Float);
        var controller = new RigAnimator(Guid.NewGuid(), rig.Id, 2, [RigAnimatorViewModel.CreateLayer(1, motion.Id)])
        {
            Parameters = [parameter]
        };
        var source = new ProjectResource(controller.Id, "Assets/Run.nvcontroller", RigResources.Write(controller));
        var copy = controller with { Id = Guid.NewGuid() };
        var instance = new RigInstance(rig.Id)
        {
            AnimationId = controller.Id,
            Parameters = [new(parameter.Id, RigParameterSource.Constant, 1)]
        };
        var bound = Sequence(instance, suspended);
        var active = new TimelineDocument(Guid.NewGuid(), "Active", "Assets/Active.nvtimeline", 320, 180, new(30))
        {
            Sequence = bound
        };
        var other = active with { Id = Guid.NewGuid(), Name = "Other", Path = "Assets/Other.nvtimeline", Sequence = new() };
        // The unsaved edit replaces the active timeline's saved binding with one using a different controller.
        var unbound = new ProjectDocument("Rig", 320, 180, active.FrameRate)
        {
            TimelineId = active.Id,
            Timelines = [active, other],
            Sequence = Sequence(instance with { AnimationId = copy.Id }, suspended),
            Resources =
            [
                new(rig.Id, "Assets/Body.nvrig", JsonSerializer.Serialize(rig)),
                new(motion.Id, "Assets/Step.nvanim", RigResources.Write(motion)),
                source,
                new(copy.Id, "Assets/Copy.nvcontroller", RigResources.Write(copy))
            ]
        };
        var document = unbound;
        using var vm = new RigAnimatorViewModel(source, () => document, _ => throw new InvalidOperationException(),
            _ => Assert.Fail(), (_, _) => Assert.Fail());
        var frame = vm.Frame;
        Assert.NotNull(frame);
        Assert.True(vm.CanRemoveParameter);
        List<bool> permissions = [];
        vm.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(vm.CanRemoveParameter))
            {
                permissions.Add(vm.CanRemoveParameter);
            }
        };
        document = otherTimeline
            ? unbound with { Timelines = [active, other with { Sequence = bound }] }
            : unbound with { Sequence = bound };
        vm.Refresh();
        Assert.False(vm.CanRemoveParameter);
        vm.ParameterKind = (int)RigParameterKind.Bool;
        vm.RemoveParameter();
        Assert.Equal(parameter, Assert.Single(vm.Parameters));
        Assert.False(vm.CanUndo);

        document = unbound;
        vm.Refresh();
        Assert.Equal([false, true], permissions);
        Assert.Same(frame, vm.Frame);
        vm.ParameterKind = (int)RigParameterKind.Bool;
        Assert.Equal(RigParameterKind.Bool, vm.Parameter!.Kind);
        vm.RemoveParameter();
        Assert.Empty(vm.Parameters);
    }

    private static TimelineSequence Sequence(RigInstance instance, bool suspended)
    {
        var clip = suspended
            ? new Clip(Guid.NewGuid(), "Empty", ClipKind.Empty, 0, 2)
            {
                SuspendedRigs = [new(instance, 0, 1, [], [], [])]
            }
            : new Clip(Guid.NewGuid(), "Body", ClipKind.Rig, 0, 2) { Rig = instance };
        return new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] };
    }
}
