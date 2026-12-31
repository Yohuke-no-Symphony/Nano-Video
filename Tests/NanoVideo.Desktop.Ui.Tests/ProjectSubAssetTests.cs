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
        var animation = new RigAnimation(Guid.NewGuid(), rig.Id, 0, []);
        var member = SubAssetStorage.Attach(parent, new(animation.Id, "Idle.nvanim", RigResources.Write(animation)));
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
            Assert.Equal(owner.FilePath, child.FilePath);
            Assert.Equal(".nvanim", child.Extension);
            Assert.Equal("RigAnimation", child.Type);
            Assert.True(child.Matches("RigPose"));
            Assert.True(child.Matches("RigAnimation"));
            Assert.True(model.CanRename && model.CanRemove);
            Assert.False(model.CanMoveSelection);
            Assert.Empty(model.Destinations([child]));
            Assert.Same(owner, Assert.Single(model.TopLevel([owner, child])));
            var menu = view.CreateContextMenu().Items.OfType<MenuItem>().ToArray();
            bool Enabled(string key) => menu.Single(item => Equals(item.Header, UiLanguage.Get(key))).IsEnabled;
            Assert.False(Enabled("StringTextFlyoutCutText"));
            Assert.False(Enabled("Move"));
            Assert.True(Enabled("Rename"));
            Assert.True(Enabled("ProjectDelete"));
            KeyPress(Key.Left);
            Assert.Same(owner, model.Selected);
            KeyPress(Key.Left);
            Assert.DoesNotContain(child, model.Visible);
            view.Ping(child);
            Assert.True(child.IsPinged && owner.Expanded);
            Assert.Same(owner, model.Selected);
            model.Search = "Idle t:subasset ext:nvanim";
            Assert.Contains(child, model.Visible);
            model.Search = "t:subasset -ext:nvanim";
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
    public async Task ChildEditsAndParentMovesRestoreThroughProjectHistoryWithOnePhysicalFile()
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
        Assert.Equal(owner, model.Find(id)!.ParentAssetId);
        Verify(original);
        await History("UndoProject");
        Verify(null);
        await History("RedoProject");
        Verify(original);
        model.Rename(model.Find(id)!, "Reach.v2");
        Verify("Reach.v2.nvanim");
        Assert.EndsWith("Reach.v2.nvanim", window.Workbench.Editors[$"motion:{id:N}"].Title);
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
        Assert.Equal($"Assets/Moved/{originalParent}/{original}", model.Find(id)!.Resource!.Path);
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
            var contents = SubAssetStorage.Unpack(parent.Resource! with { Source = File.ReadAllText(path) });
            if (name is null)
            {
                Assert.Null(model.Find(id));
                Assert.Single(contents);
                return;
            }
            var item = Assert.Single(contents, item => item.Id == id);
            Assert.Equal(name, item.Name);
            Assert.Equal(item.Path, model.Find(id)!.Resource!.Path);
            Assert.Equal(path, model.Find(id)!.FilePath);
            Assert.False(File.Exists(Path.Combine(studio.File!.DirectoryPath, item.Path)));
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
    public async Task ZeroDurationChildCanBeDroppedIntoPoseAndMotionFields()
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
