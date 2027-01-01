using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VfxAssetTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-vfx-files-");

    [AvaloniaFact]
    public void PresetsCanBeCopiedIntoTheChosenFolderWithAnIndependentIdentity()
    {
        var file = ProjectCreationService.Create(root.FullName,
            AssetFolders.Create(ProjectDocument.CreateDefault("Particles"), AssetFolders.Root, "Copies"));
        var folder = Assert.Single(file.Document.Folders);
        var tree = new AssetTreeView();
        tree.Model.SetContext(file.Document, file);
        var preset = VfxPresets.All[0];
        var row = tree.Model.Find(preset.Id)!;
        var window = new Window { Width = 560, Height = 450, Content = tree };
        try
        {
            window.Show();
            tree.SelectResource(row.Id);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(tree.Tree.ContainerFromItem(tree.Model.Selected!)!.Focus());
            Assert.True(row.ReadOnly);
            Assert.True(row.Copyable);
            Assert.False(tree.Model.CanMove(row, folder.Id));
            var items = tree.CreateContextMenu().Items.OfType<MenuItem>().ToArray();
            Assert.Contains(items, item => Equals(item.Header, UiLanguage.Get("StringTextFlyoutCopyText")));
            Assert.DoesNotContain(items, item => Equals(item.Header, UiLanguage.Get("StringTextFlyoutCutText")));
            var requests = new List<(AssetTreeRow[] Rows, Guid Target)>();
            tree.CopyRequested += (rows, target) => requests.Add((rows, target));
            window.KeyPress(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            window.KeyRelease(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            tree.SelectResource(folder.Id);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(tree.Tree.ContainerFromItem(tree.Model.Selected!)!.Focus());
            window.KeyPress(Key.V, RawInputModifiers.Meta, PhysicalKey.V, null);
            window.KeyRelease(Key.V, RawInputModifiers.Meta, PhysicalKey.V, null);
            var request = Assert.Single(requests);
            Assert.Equal(folder.Id, request.Target);
            Assert.Same(row, Assert.Single(request.Rows));
            using var transfer = new AssetTransfer(file);
            var copied = transfer.Copy(request.Rows, request.Target, TestContext.Current.CancellationToken);
            var asset = Assert.Single(copied.Graphs);
            Assert.Equal(GraphKind.Vfx, asset.Kind);
            Assert.NotEqual(preset.Id, asset.Id);
            Assert.Equal(transfer.FirstId, asset.Id);
            Assert.StartsWith("Assets/Copies/", asset.Path, StringComparison.Ordinal);
            Assert.True(File.Exists(Assert.Single(transfer.CreatedPaths) + ".meta"));
            Assert.Null(GraphPresets.NameId(asset));
            Assert.Equal(Subgraphs.Ports(preset).Select(p => p.Id), Subgraphs.Ports(asset).Select(p => p.Id));
            Assert.Equal(VfxGraphs.Compile(preset, []).Evaluate(.2), VfxGraphs.Compile(asset, []).Evaluate(.2));
            ProjectStore.Persist(file with { Document = copied });
            transfer.Accept();
            var reopened = ProjectStore.Open(file.Path);
            var saved = Assert.Single(reopened.Document.Graphs);
            Assert.Equal(asset.Id, saved.Id);
            tree.Model.SetContext(reopened.Document, reopened);
            Assert.True(tree.Model.Find(preset.Id)!.ReadOnly);
            Assert.True(tree.Model.Find(saved.Id)!.Editable);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MixedPresetPastePreservesTypesAndRollbackRemovesOnlyTheNewFiles()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Effects"));
        var model = new AssetTreeViewModel();
        model.SetContext(file.Document, file);
        var rows = new[] { model.Find(TransitionPresets.All[0].Id)!, model.Find(VfxPresets.All[0].Id)! };
        var assets = Path.Combine(file.DirectoryPath, "Assets");
        var before = Directory.GetFiles(assets, "*", SearchOption.AllDirectories).Order().ToArray();
        using (var transfer = new AssetTransfer(file))
        {
            var next = transfer.Copy(rows, AssetFolders.Root, TestContext.Current.CancellationToken);
            Assert.Single(next.Graphs, g => g.Kind == GraphKind.Transition);
            Assert.Single(next.Graphs, g => g.Kind == GraphKind.Vfx);
            Assert.Equal(2, transfer.CreatedPaths.Count);
            Assert.All(transfer.CreatedPaths, path => Assert.True(File.Exists(path + ".meta")));
        }
        Assert.Equal(before, Directory.GetFiles(assets, "*", SearchOption.AllDirectories).Order().ToArray());
    }

    public void Dispose() => root.Delete(true);
}
