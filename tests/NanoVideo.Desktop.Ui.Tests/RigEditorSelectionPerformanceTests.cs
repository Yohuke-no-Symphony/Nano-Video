using Avalonia.Headless.XUnit;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigEditorSelectionPerformanceTests
{
    [AvaloniaFact]
    public void ChangingBoneSelectionKeepsTestFrameAndRedrawsOnce()
    {
        var root = new RigBone(Guid.NewGuid(), "Bone", default, 1);
        List<RigBone> bones = [root];
        for (var i = 1; i < 180; i++)
        {
            bones.Add(new(Guid.NewGuid(), $"Bone {i}", new(1, 0), 1) { ParentId = bones[^1].Id });
        }
        var asset = new RigAsset(Guid.NewGuid(), 360, 90) { Bones = [.. bones] };
        using var vm = new RigEditorViewModel(asset, () => [], _ => throw new InvalidOperationException(),
            _ => Task.FromResult(true), _ => { });
        vm.Mode = 4;
        vm.TreeFilter = "Bone";
        vm.SelectNodes(false, [bones[1].Id]);
        var frame = vm.Frame;
        Assert.NotNull(frame);
        var redraws = 0;
        vm.Redraw += () => redraws++;
        for (var i = 0; i < 12; i++)
        {
            var index = i % 2 == 0 ? 20 : bones.Count - 1;
            vm.SelectNodes(false, [bones[index].Id]);
            Assert.Equal(bones[index].Id, Assert.Single(vm.SelectedBones));
            Assert.Equal(bones[index - 1].Id, vm.SelectedParent!.Id);
        }
        Assert.Equal(12, redraws);
        Assert.Same(frame, vm.Frame);
        Assert.False(vm.CanUndo);

        vm.SelectNodes(false, [bones[^1].Id, root.Id]);
        Assert.Equal(13, redraws);
        Assert.Equal(2, vm.SelectedBones.Count);
        vm.TreeFilter = "";
        vm.ToggleNode(vm.Bones[0], "expand");
        Assert.Single(vm.Bones);
        vm.BoneIndex = 10;
        Assert.Equal(bones.Count, vm.Bones.Length);
        Assert.Equal(bones[10].Id, Assert.Single(vm.SelectedBones));
    }
}
