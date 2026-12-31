using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetPackageWindowTests
{
    [AvaloniaFact]
    public async Task UndoingAnActionImportLeavesTheRigAndOtherActionsUntouched()
    {
        await using var fixture = new McpStudioFixture();
        fixture.Host.Configure(fixture.Host.Settings with { AutoRefreshAssets = false });
        var studio = fixture.Studio;
        var token = TestContext.Current.CancellationToken;
        var source = RigEditorFixture.Create(Path.Combine(fixture.Root, "Source"));
        var rig = source.Document.Resources.Single(item => item.Extension == ".nvrig");
        ProjectResource Action(string name)
        {
            var id = Guid.NewGuid();
            return new(id, $"Assets/{name}", RigResources.Write(new RigAnimation(id, rig.Id, 3, [])));
        }
        var first = Action("Idle.nvanim");
        var second = Action("Walk.nvanim");
        var project = source with { Document = source.Document with { Resources = [rig, first, second] } };
        async Task Import(ProjectResource item)
        {
            var path = Path.Combine(fixture.Root, item.Name + ".nvpackage");
            AssetPackage.Export(project, [item.Id], path, token: token);
            var review = AssetPackage.Open(path, token).Review(studio.File!, token);
            await studio.PublishAssetPackageAsync(review, new AssetPackageViewModel(review, false).Choices);
        }
        await Import(first);
        var path = studio.File!.Path;
        var rigPath = Path.Combine(studio.File.DirectoryPath, rig.Path);
        var actionPath = Path.Combine(studio.File.DirectoryPath, second.Path);
        var prior = await File.ReadAllBytesAsync(rigPath, token);
        Assert.DoesNotContain(studio.Document.Resources, item => item.Id == second.Id);
        await Import(second);
        var imported = await File.ReadAllBytesAsync(actionPath, token);
        Assert.True(File.Exists(actionPath + ".meta"));
        Assert.Equal(prior, await File.ReadAllBytesAsync(rigPath, token));
        Assert.Equal(2, ProjectStore.Open(path).Document.Resources.Count(RigResources.IsAnimation));
        await Execute(studio, "UndoProject");
        Assert.False(File.Exists(actionPath));
        Assert.False(File.Exists(actionPath + ".meta"));
        Assert.Equal(prior, await File.ReadAllBytesAsync(rigPath, token));
        Assert.Equal(first.Id, ProjectStore.Open(path).Document.Resources.Single(RigResources.IsAnimation).Id);
        await Execute(studio, "RedoProject");
        Assert.Equal(imported, await File.ReadAllBytesAsync(actionPath, token));
        Assert.True(File.Exists(actionPath + ".meta"));
        Assert.Equal(prior, await File.ReadAllBytesAsync(rigPath, token));
        Assert.Equal(2, ProjectStore.Open(path).Document.Resources.Count(RigResources.IsAnimation));
        Assert.False(TimelineFiles.HasExternalChanges(studio.File!));
    }

    [AvaloniaFact]
    public async Task DropReviewCancelConfirmUpdateAndHistoryUseOnlyTheImportedFiles()
    {
        await using var fixture = new McpStudioFixture();
        fixture.Host.Configure(fixture.Host.Settings with { AutoRefreshAssets = false });
        var studio = fixture.Studio;
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(fixture.Root, "Studio.nvpackage");
        var directory = Directory.CreateDirectory(Path.Combine(fixture.Root, "Source", "Assets"));
        var image = Path.Combine(directory.FullName, "Mask.png");
        await File.WriteAllBytesAsync(image, [1, 3, 5], token);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Mask.png");
        var input = new VisualNode(Guid.NewGuid(), "Image", "Matte", 0, 0) { AssetId = asset.Id };
        var entry = new GraphAsset(Guid.NewGuid(), "Matte", new([input], [])) { Kind = GraphKind.Filter };
        var source = new ProjectFile(Path.Combine(fixture.Root, "Source", "Source.nvproj"), ProjectDocument.CreateDefault("Source") with
        {
            Graphs = [entry], Assets = [asset]
        });
        AssetPackage.Export(source, [entry.Id], path, token: token);
        Assert.Contains(studio.Window.Commands, command => command.Id == "AssetPackageImport");
        Assert.Contains(studio.Window.Commands, command => command.Id == "AssetPackageExport");
        var cancelled = studio.ImportProjectFilesAsync([path], AssetFolders.Root);
        var preview = await Open(studio, cancelled, token);
        var files = Assert.IsType<AssetPackageViewModel>(preview.DataContext).Rows;
        Assert.Equal(["Graph", "Image"], files.Select(file => file.Icon).Order());
        Click(preview, "None");
        Assert.False(preview.FindControl<Button>("Confirm")!.IsEnabled);
        Click(preview, "All");
        Assert.True(preview.FindControl<Button>("Confirm")!.IsEnabled);
        preview.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await cancelled;
        Assert.Empty(studio.Document.Graphs);
        var import = studio.ImportProjectFilesAsync([path], AssetFolders.Root);
        Click(await Open(studio, import, token), "Confirm");
        await import;
        var graph = Assert.Single(studio.Document.Graphs);
        var media = Assert.Single(studio.Document.Assets);
        var file = studio.File!;
        var graphFile = AssetDisk.Resolve(file.DirectoryPath, graph.Path);
        var textureFile = AssetCatalog.Resolve(file, media);
        Assert.Equal(media.Id, Assert.Single(graph.Graph.Nodes).AssetId);
        Assert.True(File.Exists(textureFile + ".meta"));
        Assert.True(File.Exists(graphFile + ".meta"));
        await File.WriteAllBytesAsync(image, [7, 9], token);
        var updated = entry with { Category = "Masks" };
        AssetPackage.Export(source with { Document = source.Document with { Graphs = [updated] } }, [entry.Id], path,
            overwrite: true, token: token);
        var replace = studio.ImportProjectFilesAsync([path], AssetFolders.Root);
        var confirm = await Open(studio, replace, token);
        var model = Assert.IsType<AssetPackageViewModel>(confirm.DataContext);
        Assert.All(model.Rows, row => Assert.Equal(AssetImportAction.Update, row.Option!.Action));
        Click(confirm, "Confirm");
        await replace;
        Assert.Equal("Masks", ProjectStore.Open(file.Path).Document.Graphs.Single().Category);
        Assert.Equal(media.Id, Assert.Single(studio.Document.Assets).Id);
        Assert.Equal(new byte[] { 7, 9 }, await File.ReadAllBytesAsync(textureFile, token));
        File.Delete(path);
        File.Delete(image);
        await Execute(studio, "UndoProject");
        Assert.Equal(new byte[] { 1, 3, 5 }, await File.ReadAllBytesAsync(textureFile, token));
        Assert.Equal("", ProjectStore.Open(file.Path).Document.Graphs.Single().Category);
        await Execute(studio, "UndoProject");
        Assert.Empty(studio.Document.Graphs);
        Assert.False(File.Exists(graphFile));
        Assert.False(File.Exists(textureFile + ".meta"));
        Assert.Empty(ProjectStore.Open(file.Path).Document.Assets);
        await Execute(studio, "RedoProject");
        await Execute(studio, "RedoProject");
        Assert.Equal(new byte[] { 7, 9 }, await File.ReadAllBytesAsync(textureFile, token));
        var reopened = ProjectStore.Open(file.Path);
        Assert.Equal("Masks", reopened.Document.Graphs.Single().Category);
        Assert.Equal(graph.Id, reopened.Document.Graphs.Single().Id);
        Assert.False(TimelineFiles.HasExternalChanges(reopened));
    }

    [AvaloniaFact]
    public void ClearingExportAndReselectingARootRestoresItsDependencies()
    {
        var group = Guid.NewGuid();
        var graph = Guid.NewGuid();
        var image = Guid.NewGuid();
        var script = Guid.NewGuid();
        var model = new AssetPackageViewModel(
        [
            new(group, "Assets/Shared", "Folder", [], false, 0),
            new(graph, "Assets/Title.nvgraph", "Graph", [image], true, 110),
            new(image, "Assets/Shared/Mask.png", "Image", [group], false, 70),
            new(script, "Assets/Shared/Tool.cs", "Script", [group], false, 52)
        ], [graph]);
        AssetPackageRow Row(Guid id) => model.Rows.Single(row => row.Id == id);
        Assert.Null(Row(group).Checked);
        model.SelectAll(false);
        Assert.False(model.Ready);
        Row(graph).Toggle();
        Assert.True(Row(image).Checked);
        Assert.Null(Row(group).Checked);
        Assert.Contains(Row(graph).Path, Row(image).Detail);
        Row(image).Toggle();
        Assert.Contains(Row(image).Path, model.Notes);
        model.Dependencies = false;
        Assert.Equal([graph], model.Selection);
        model.Dependencies = true;
        model.Scripts = true;
        Assert.True(Row(group).Checked);
        Assert.Equal(3, model.Selection.Length);
        Row(group).Expand();
        Assert.Equal(2, model.Rows.Length);
        Assert.Equal(3, model.Selection.Length);
        Row(group).Expand();
        Row(script).Toggle();
        Assert.False(Row(script).Checked);
        model.Scripts = false;
        model.Scripts = true;
        Assert.True(Row(script).Checked);
    }

    [AvaloniaFact]
    public async Task CopyingAFolderCopiesItsContentsAndLeavesTheOriginalInPlace()
    {
        await using var fixture = new McpStudioFixture();
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(fixture.Root, "Shapes.nvpackage");
        var graph = new GraphAsset(Guid.NewGuid(), "Shape", new([], []))
        {
            Path = "Assets/Shapes/Shape.nvgraph", Kind = GraphKind.Filter
        };
        var file = ProjectCreationService.Create(fixture.Root, ProjectDocument.CreateDefault("Shapes") with
        {
            Graphs = [graph]
        });
        AssetPackage.Export(file, [graph.Id], path, token: token);
        var review = AssetPackage.Open(path, token).Review(file, token);
        var model = new AssetPackageViewModel(review, false);
        var folder = model.Rows.Single(row => row.Branch);
        folder.Option = folder.Options.Single(option => option.Action == AssetImportAction.Copy);
        Assert.All(model.Choices.Values, action => Assert.Equal(AssetImportAction.Copy, action));
        Assert.True(model.Ready);
        using var plan = review.Prepare(model.Choices, token);
        var graphs = ProjectStore.Open(plan.Commit().Path).Document.Graphs;
        Assert.Equal(2, graphs.Length);
        Assert.Equal(graph.Path, graphs.Single(item => item.Id == graph.Id).Path);
        Assert.Equal("Assets/Shapes 2/Shape.nvgraph", graphs.Single(item => item.Id != graph.Id).Path);
    }

    [AvaloniaFact]
    public async Task OnlyTheLatestExternalReplacementCanEnableImport()
    {
        await using var fixture = new McpStudioFixture();
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(fixture.Root, "Partial.nvpackage");
        var assets = Directory.CreateDirectory(Path.Combine(fixture.Root, "Partial", "Assets"));
        await File.WriteAllBytesAsync(Path.Combine(assets.FullName, "Original.png"), [1, 2], token);
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Original.png");
        var node = new VisualNode(Guid.NewGuid(), "Image", "Image", 0, 0) { AssetId = image.Id };
        var graph = new GraphAsset(Guid.NewGuid(), "Image", new([node], [])) { Kind = GraphKind.Filter };
        var source = new ProjectFile(Path.Combine(fixture.Root, "Partial", "Partial.nvproj"),
            ProjectDocument.CreateDefault("Partial") with { Graphs = [graph], Assets = [image] });
        AssetPackage.Export(source, [graph.Id], path, includeDependencies: false, token: token);
        var file = fixture.Studio.File!;
        var local = image with { Id = Guid.NewGuid(), Path = "Assets/Local.png" };
        await File.WriteAllBytesAsync(AssetDisk.Resolve(file.DirectoryPath, local.Path), [3, 4], token);
        file = ProjectStore.Persist(file with { Document = file.Document with { Assets = [local] } });
        var review = AssetPackage.Open(path, token).Review(file, token);
        var model = new AssetPackageViewModel(review, false);
        var replacement = Assert.Single(model.Replacements);
        Assert.False(model.Ready);
        replacement.Index = 1;
        var previous = model.PendingReview;
        replacement.Index = 0;
        await Task.WhenAll(previous, model.PendingReview);
        Assert.False(model.Ready);
        replacement.Index = 1;
        await model.PendingReview;
        Assert.True(model.Ready, model.Notes);
        Assert.Equal(local.Id, model.Review!.Replacements[image.Id]);
        using var plan = model.Review.Prepare(model.Choices, token);
        Assert.Equal(local.Id, Assert.Single(Assert.Single(plan.Result.Document.Graphs).Graph.Nodes).AssetId);
    }

    [AvaloniaFact]
    public async Task DecliningExternalCodeOrFailingCompilationDoesNotWriteThePackage()
    {
        await using var fixture = new McpStudioFixture(trustFixture: true);
        var token = TestContext.Current.CancellationToken;
        var studio = fixture.Studio;
        var file = studio.File!;
        var before = studio.Document;
        var path = Path.Combine(fixture.Root, "Code.nvpackage");
        var code = new ScriptAsset(Guid.NewGuid(), "Code", "InvalidTool", "public class InvalidTool { int X = ; }", [])
        {
            Path = "Assets/InvalidTool.cs", TypeName = "InvalidTool"
        };
        AssetPackage.Export(file with { Document = before with { Scripts = [code] } }, [code.Id], path, token: token);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            studio.ImportProjectFilesAsync([path, file.Path], AssetFolders.Root));
        var review = AssetPackage.Open(path, token).Review(file, token);
        var choices = new AssetPackageViewModel(review, false).Choices;
        var declined = studio.PublishAssetPackageAsync(review, choices);
        Assert.Single(studio.Window.OwnedWindows).Close(1);
        await declined;
        Assert.Same(before, studio.Document);
        var confirmed = studio.PublishAssetPackageAsync(review, choices);
        Assert.Single(studio.Window.OwnedWindows).Close(2);
        await Assert.ThrowsAsync<InvalidDataException>(() => confirmed);
        Assert.Same(before, studio.Document);
        Assert.False(File.Exists(AssetDisk.Resolve(file.DirectoryPath, code.Path)));
        Assert.Empty(ProjectStore.Open(file.Path).Document.Scripts);
        Assert.False(TimelineFiles.HasExternalChanges(file));
    }

    [AvaloniaFact]
    public async Task ReviewCannotCommitAfterTheTargetWasEdited()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        var token = TestContext.Current.CancellationToken;
        var entry = new GraphAsset(Guid.NewGuid(), "Original", new([], [])) { Kind = GraphKind.Filter };
        var path = Path.Combine(fixture.Root, "Original.nvpackage");
        AssetPackage.Export(studio.File! with { Document = studio.Document with { Graphs = [entry] } }, [entry.Id], path,
            token: token);
        var review = AssetPackage.Open(path, token).Review(studio.File!, token: token);
        studio.Edit(studio.Document with { Name = "Edited" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => studio.PublishAssetPackageAsync(review, new AssetPackageViewModel(review, false).Choices));
        Assert.Equal("Edited", studio.Document.Name);
        Assert.Empty(ProjectStore.Open(studio.File!.Path).Document.Graphs);
    }

    private static async Task<AssetPackageWindow> Open(StudioController studio, Task task, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (studio.Window.OwnedWindows.Count == 0 && !task.IsCompleted)
        {
            await Task.Delay(10, timeout.Token);
        }
        if (task.IsFaulted)
        {
            await task;
        }
        return Assert.IsType<AssetPackageWindow>(Assert.Single(studio.Window.OwnedWindows));
    }

    private static async Task Execute(StudioController studio, string id)
    {
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(item => item.Id == id).Command);
        var task = command.ExecuteAsync(null);
        while (!task.IsCompleted)
        {
            if (studio.Window.OwnedWindows.FirstOrDefault() is { } dialog)
            {
                var message = string.Join(" ", dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));
                dialog.Close();
                Assert.Fail(message);
            }
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        await task;
    }

    private static void Click(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var button = window.FindControl<Button>(name)!;
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
