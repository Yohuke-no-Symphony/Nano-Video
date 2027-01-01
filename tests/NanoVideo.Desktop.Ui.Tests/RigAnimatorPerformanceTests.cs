using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigAnimatorPerformanceTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void StateSelectionReusesMaskAndLayerDataButEditsRefreshThem()
    {
        var rig = new RigAsset(Guid.NewGuid(), 320, 180)
        {
            Bones = Enumerable.Range(0, 80).Select(i => new RigBone(Guid.NewGuid(), $"Bone {i}", default, 10)).ToArray()
        };
        var motion = new RigAnimation(Guid.NewGuid(), rig.Id, 2, []);
        var mask = new RigMask(Guid.NewGuid(), rig.Id);
        var states = Enumerable.Range(0, 128).Select(i => new RigState(Guid.NewGuid(), $"State {i}", motion.Id)).ToArray();
        var events = states.Skip(1).Select((s, i) => new RigTransition(states[i].Id, s.Id, i + 1)).ToArray();
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Arm", states[0].Id, states, events) { MaskId = mask.Id };
        var controller = new RigAnimator(Guid.NewGuid(), rig.Id, 130, [layer]);
        var source = new ProjectResource(controller.Id, "Assets/Move.nvcontroller", RigResources.Write(controller));
        var document = new ProjectDocument("Rig", 320, 180, new(30))
        {
            Resources =
            [
                new(rig.Id, "Assets/Body.nvrig", JsonSerializer.Serialize(rig)),
                new(motion.Id, "Assets/Step.nvanim", RigResources.Write(motion)),
                new(mask.Id, "Assets/Arm.nvasset", RigResources.Write(mask)),
                source
            ]
        };
        using var vm = new RigAnimatorViewModel(source, () => document, _ => throw new InvalidOperationException(),
            _ => Assert.Fail(), (_, _) => Assert.Fail());
        vm.SelectNode(0);
        var rows = vm.StateRows;
        var weights = vm.MaskRows;
        var transitions = vm.EventRows;
        Assert.NotEmpty(weights);
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 1; i <= 24; i++)
        {
            vm.SelectNode(i);
            _ = vm.MaskRows;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        output.WriteLine($"128 states, 80 bones, 24 selections with mask labels: {allocated} bytes");
        Assert.Same(rows, vm.StateRows);
        Assert.Same(transitions, vm.EventRows);
        Assert.Same(weights, vm.MaskRows);
        vm.StateName = "Changed";
        Assert.Equal("Changed", vm.StateRows[24].Title);
        Assert.Contains("Changed", vm.EventRows[23].Title);
        vm.MaskWeight = .25;
        Assert.NotEqual(weights[0], vm.MaskRows[0]);
        vm.Undo();
        Assert.Equal(weights[0], vm.MaskRows[0]);
    }
}
