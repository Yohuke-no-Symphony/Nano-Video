using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigEditorImageSelectionTests
{
    private readonly ProjectAsset a = new(Guid.NewGuid(), AssetKind.Image, "Assets/Left/rest.png");
    private readonly ProjectAsset b = new(Guid.NewGuid(), AssetKind.Image, "Assets/Right/rest.png");
    private ProjectAsset[] images = [];

    private RigEditorViewModel Open(params ProjectAsset[] layers)
    {
        var root = new RigBone(Guid.NewGuid(), "Root", default, 10);
        var mesh = RigMesh.Grid(root.Id, default, new(32, 32));
        var rig = new RigAsset(Guid.NewGuid(), 32, 32)
        {
            Bones = [root],
            Slots = layers.Select((layer, i) => new RigSlot(Guid.NewGuid(), $"Layer {i}", layer.Id, mesh)).ToArray()
        };
        return new(rig, () => images, _ =>
        {
            using var bitmap = new SKBitmap(32, 32);
            return SKImage.FromBitmap(bitmap);
        }, _ => Task.FromResult(true), _ => { });
    }

    [AvaloniaFact]
    public void ImagePickerFollowsLayerThroughReplacementHistoryAndRefresh()
    {
        images = [a, b];
        using var vm = Open(b, a);
        var view = new RigEditorWindow { DataContext = vm };
        var window = new Window { Width = 1060, Height = 760, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var picker = Assert.Single(view.GetLogicalDescendants().OfType<ComboBox>(),
                c => ReferenceEquals(c.ItemsSource, vm.ImageNames));
            void Bound(ProjectAsset expected)
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(expected.Id, vm.Slot!.ImageId);
                Assert.Equal(expected.Id, vm.Images.ElementAtOrDefault(vm.ImageIndex)?.Id);
                Assert.Equal(vm.ImageIndex, picker.SelectedIndex);
            }
            Bound(b);
            picker.SelectedIndex = 0;
            vm.AssignImageCommand.Execute(null);
            Bound(a);
            vm.Undo();
            Bound(b);
            vm.Redo();
            Bound(a);
            images = [b, a];
            vm.RefreshImages();
            Bound(a);
            vm.Undo();
            Bound(b);
            vm.RemoveSlotCommand.Execute(null);
            Bound(a);
            vm.Undo();
            Bound(a);
            vm.SlotIndex = 0;
            Bound(b);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RefreshPreservesExplicitCandidateByIdAndNeverSubstitutesForMissingBinding()
    {
        images = [a, b];
        using var vm = Open(a);
        vm.ImageIndex = 1;
        images = [b, a];
        vm.RefreshImages();
        Assert.Equal(b.Id, vm.Images.ElementAtOrDefault(vm.ImageIndex)?.Id);
        Assert.Equal(a.Id, vm.Slot!.ImageId);
        vm.Reload(vm.Draft);
        Assert.Equal(a.Id, vm.Images.ElementAtOrDefault(vm.ImageIndex)?.Id);
        images = [b];
        vm.RefreshImages();
        Assert.Equal(-1, vm.ImageIndex);
        vm.AssignImageCommand.Execute(null);
        Assert.Equal(a.Id, vm.Slot!.ImageId);
        Assert.False(vm.Dirty);
        images = [b, a];
        vm.RefreshImages();
        Assert.Equal(1, vm.ImageIndex);
    }
}
