using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectSubAssetTests
{
    [AvaloniaTheory]
    [InlineData(false, 16)]
    [InlineData(true, 16)]
    [InlineData(true, 64)]
    public void ChildrenFoldSearchAndNavigateWithoutBecomingMovableFiles(bool columns, int size)
    {
        var rig = new RigAsset(Guid.NewGuid(), 320, 180) { Bones = [new(Guid.NewGuid(), "Root", default, 40)] };
        var parent = new ProjectResource(rig.Id, "Assets/Roles/Hero.nvrig", JsonSerializer.Serialize(rig));
        var origin = new AssetOrigin(parent.Id, "arm", "Arm.nvasset");
        var mask = new RigMask(origin.StableId(), rig.Id);
        var member = new ProjectResource(mask.Id, "Assets/.nvimport-arm.nvasset", RigResources.Write(mask))
        {
            Origin = origin
        };
        var document = AssetFolders.Create(ProjectDocument.CreateDefault("Actors"), AssetFolders.Root, "Roles") with
        {
            Resources = [member, parent]
        };
        var folder = document.Folders.Single().Id;
        var view = new AssetTreeView();
        var model = view.Model;
        model.SetContext(document, null);
        model.TwoColumns = columns;
        model.ThumbnailSize = size;
        var owner = model.Find(parent.Id)!;
        var child = model.Find(member.Id)!;
        var window = new Window { Content = view, Width = 580, Height = 500 };
        try
        {
            window.Show();
            view.SelectResource(owner.Id);
            Assert.True(owner.HasOutputs);
            Assert.False(owner.Expanded);
            Assert.DoesNotContain(child, model.Visible);
            KeyPress(Key.Right);
            Assert.True(owner.Expanded);
            Assert.Contains(child, model.Visible);
            KeyPress(Key.Right);
            Assert.Same(child, model.Selected);
            Assert.Equal(folder, model.CurrentFolder);
            Assert.Equal(member.Path, child.FilePath);
            Assert.True(AssetDisk.IsImportOutput(child.FilePath!));
            Assert.Equal(".nvasset", child.Extension);
            Assert.Equal("DataAsset", child.Type);
            Assert.True(child.IsRigMask);
            Assert.True(child.ReadOnly);
            Assert.False(model.CanRename || model.CanRemove);
            Assert.False(model.CanMoveSelection);
            Assert.Empty(model.Destinations([child]));
            Assert.Same(owner, Assert.Single(model.TopLevel([owner, child])));
            KeyPress(Key.Left);
            Assert.Same(owner, model.Selected);
            KeyPress(Key.Left);
            Assert.DoesNotContain(child, model.Visible);
            view.Ping(child);
            Assert.True(child.IsPinged && owner.Expanded);
            Assert.Same(owner, model.Selected);
            model.Search = "Arm t:subasset ext:nvasset";
            Assert.Contains(child, model.Visible);
            model.Search = "t:subasset -ext:nvasset";
            Assert.DoesNotContain(child, model.Visible);
            view.SelectResource(child.Id);
            Assert.Null(model.Search);
            model.TwoColumns = !columns;
            Assert.Same(child, model.Selected);
            Assert.Equal(folder, model.CurrentFolder);
            Assert.Contains(child, model.Visible);
        }
        finally
        {
            window.Close();
        }

        void KeyPress(Key key)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var cell = Assert.IsType<ListBoxItem>(view.Tree.ContainerFromItem(model.Selected!));
            cell.Focus(NavigationMethod.Tab);
            window.KeyPress(key, RawInputModifiers.None, key == Key.Right ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft, null);
        }
    }

    [AvaloniaFact]
    public async Task ActionsMoveIndependentlyAndRestoreThroughProjectHistory()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var window = studio.Window;
        var tree = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        var model = tree.Model;
        await studio.ResourceCommandAsync("NewRig", null);
        var rig = Assert.Single(studio.RigEditors).Value;
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Draft.Id);
        var action = Assert.Single(studio.MotionEditors).Value;
        var id = action.Draft.Id;
        var owner = rig.Draft.Id;
        var original = model.Find(id)!.Name;
        var originalParent = model.Find(owner)!.Name;
        Assert.Null(model.Find(id)!.ParentAssetId);
        var originalPath = model.Find(id)!.Resource!.Path;
        Verify(original);
        await History("UndoProject");
        Verify(null);
        await History("RedoProject");
        Verify(original);
        model.Rename(model.Find(id)!, "Reach.v2");
        Verify("Reach.v2.nvanim");
        Assert.Equal("Reach.v2.nvanim", action.DraftName);
        model.Rename(model.Find(owner)!, "Renamed");
        Assert.Equal("Renamed.nvrig", rig.DraftName);
        Verify("Reach.v2.nvanim");
        await History("UndoProject");
        Assert.Equal(originalParent, rig.DraftName);
        await History("UndoProject");
        Verify(original);
        model.CreateFolder(AssetFolders.Root, "Shared");
        var destination = studio.Document.Folders.Single(item => item.Name == "Shared").Id;
        model.Move(model.Find(owner)!, destination);
        Verify(original);
        model.Rename(model.Find(destination)!, "Moved");
        Assert.Equal(originalPath, model.Find(id)!.Resource!.Path);
        Verify(original);
        await History("UndoProject");
        await History("UndoProject");
        Verify(original);
        model.Remove(model.Find(id)!);
        Verify(null);
        await History("UndoProject");
        Verify(original);
        await History("RedoProject");
        Verify(null);

        Task History(string command) => Assert.IsAssignableFrom<IAsyncRelayCommand>(
            window.Commands.Single(item => item.Id == command).Command).ExecuteAsync(null);

        void Verify(string? name)
        {
            var parent = model.Find(owner)!;
            var path = parent.FilePath!;
            Assert.True(File.Exists(path + ".meta"));
            Assert.DoesNotContain("SubAssets", File.ReadAllText(path));
            if (name is null)
            {
                Assert.Null(model.Find(id));
                Assert.False(File.Exists(Path.Combine(studio.File!.DirectoryPath, originalPath)));
                return;
            }
            var item = model.Find(id)!;
            Assert.Equal(name, item.Name);
            Assert.NotEqual(path, item.FilePath);
            Assert.True(File.Exists(item.FilePath + ".meta"));
            Assert.Equal(item.Resource!.Source, File.ReadAllText(item.FilePath!));
        }
    }

    [Fact]
    public void DeletingIndependentMasksPreservesMetadataAndRejectsConflictsInBothDirections()
    {
        var root = Directory.CreateTempSubdirectory("nv-mask-delete-");
        try
        {
            var original = RigEditorFixture.Create(root.FullName);
            var rig = Assert.Single(original.Document.Resources);
            var mask = new RigMask(Guid.NewGuid(), rig.Id);
            var resource = new ProjectResource(mask.Id, "Assets/Arm.nvasset", RigResources.Write(mask));
            var document = original.Document with { Resources = [rig, resource] };
            var file = ProjectStore.Open(ProjectStore.Persist(original with { Document = document }).Path);
            var path = AssetDisk.Resolve(root.FullName, resource.Path);
            var meta = path + ".meta";
            var bytes = File.ReadAllBytes(path);
            var metadata = File.ReadAllBytes(meta);
            var next = file.Document with { Resources = file.Document.Resources.Where(item => item.Id != mask.Id).ToArray() };
            File.AppendAllText(path, " ");
            Assert.Throws<IOException>(() => AssetOperations.Apply(file, next, out _));
            Assert.Equal(resource.Source + " ", File.ReadAllText(path));
            File.WriteAllBytes(path, bytes);
            var removed = file with { Document = AssetOperations.Apply(file, next, out var history) };
            Assert.NotNull(history);
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(meta));
            File.WriteAllText(meta, "occupied");
            Assert.Throws<IOException>(() => history.Restore(file, undo: true));
            Assert.False(File.Exists(path));
            Assert.Equal("occupied", File.ReadAllText(meta));
            File.Delete(meta);
            history.Restore(file, undo: true);
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(metadata, File.ReadAllBytes(meta));
            File.AppendAllText(meta, " ");
            Assert.Throws<IOException>(() => history.Restore(removed, undo: false));
            Assert.Equal(bytes, File.ReadAllBytes(path));
            File.WriteAllBytes(meta, metadata);
            File.AppendAllText(path, " ");
            Assert.Throws<IOException>(() => history.Restore(removed, undo: false));
            Assert.Equal(resource.Source + " ", File.ReadAllText(path));
            File.WriteAllBytes(path, bytes);
            history.Restore(removed, undo: false);
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(meta));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task MaskInspectorRecognizesTheBuiltInTypeAndOpensOnlyAssignedMasks()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var window = studio.Window;
        await studio.ResourceCommandAsync("NewRig", null);
        var rig = Assert.Single(studio.RigEditors).Value;
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Draft.Id);
        var controller = Assert.Single(studio.MotionEditors).Value;
        controller.NewMask();
        var id = controller.Mask!.Id;
        controller.Save();
        Assert.False(controller.Dirty, controller.Status);
        var tree = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        var inspector = Assert.IsType<ScrollViewer>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Body.Content);
        window.ShowPanel(WorkbenchPanel.Properties);
        tree.Model.Rename(tree.Model.Find(controller.Draft.Id)!, "Main");
        Assert.Equal("Main.nvcontroller", controller.DraftName);
        Inspect(controller.Draft.Id, "RigAnimator.Title");
        Inspect(controller.State!.AnimationId, "Rig.Motion");
        Inspect(id, "Animator.Mask");
        Assert.Contains(inspector.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == rig.DraftName);
        Assert.Contains(inspector.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == controller.DraftName);
        var open = MaskButton();
        Assert.True(open.IsEnabled);
        controller.ShowMask = false;
        open.Command!.Execute(null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Assert.True(controller.IsLayer && controller.ShowMask);
        controller.MaskIndex = 0;
        Inspect(controller.Draft.Id, "RigAnimator.Title");
        Inspect(id, "Animator.Mask");
        Assert.False(MaskButton().IsEnabled);
        Assert.False(tree.CreateContextMenu().Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, UiLanguage.Get("ProjectOpen"))).IsEnabled);

        Button MaskButton() => inspector.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "OpenRigMask");

        void Inspect(Guid asset, string type)
        {
            tree.SelectResource(asset);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var labels = inspector.GetVisualDescendants().OfType<TextBlock>().Select(label => label.Text).ToArray();
            Assert.Contains(UiLanguage.Get(type), labels);
            Assert.DoesNotContain(labels, value => value?.Contains(RigMask.TYPE_ID, StringComparison.Ordinal) == true);
        }
    }

    [AvaloniaFact]
    public async Task ZeroDurationActionCanBeDroppedIntoPoseAndMotionFields()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var window = studio.Window;
        await studio.ResourceCommandAsync("NewRig", null);
        var rig = Assert.Single(studio.RigEditors).Key;
        await studio.ResourceCommandAsync("NewRigAnimation", rig);
        var action = Assert.Single(studio.MotionEditors).Value;
        action.Duration = 0;
        action.Save();
        Assert.False(action.Dirty, action.Status);
        await studio.ResourceCommandAsync("InsertRig", rig);
        window.ShowPanel(WorkbenchPanel.Properties);
        var tree = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        var row = tree.Model.Find(action.Draft.Id)!;
        Assert.True(row.Matches("RigPose"));
        Assert.True(row.Matches("RigAnimation"));
        await Drop("RigPose");
        Assert.Equal(action.Draft.Id, studio.Document.Sequence.Tracks[0].Clips[0].Rig!.PoseId);
        await Drop("RigMotion");
        Assert.Equal(action.Draft.Id, studio.Document.Sequence.Tracks[0].Clips[0].Rig!.AnimationId);

        async Task Drop(string name)
        {
            await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var field = window.GetVisualDescendants().OfType<AssetReferencePicker>().Single(item => item.Picker.Name == name);
            using var data = new DataTransfer();
            data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, tree.Model.Find(action.Draft.Id)!));
            var drop = new DragEventArgs(DragDrop.DropEvent, data, field, default, KeyModifiers.None);
            field.RaiseEvent(drop);
            Assert.Equal(DragDropEffects.Copy, drop.DragEffects);
            await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        }
    }
}
