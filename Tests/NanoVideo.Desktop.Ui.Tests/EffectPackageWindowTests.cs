using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Effects;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class EffectPackageWindowTests
{
    [AvaloniaFact]
    public async Task DropReviewCancelConfirmUpdateAndHistoryUseOnlyTheImportedFiles()
    {
        await using var fixture = new McpStudioFixture();
        fixture.Host.Configure(fixture.Host.Settings with { AutoRefreshAssets = false });
        var studio = fixture.Studio;
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(fixture.Root, "Studio.nveffect");
        var image = Path.Combine(fixture.Root, "Mask.png");
        await File.WriteAllBytesAsync(image, [1, 3, 5], token);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, image, true);
        var input = new VisualNode(Guid.NewGuid(), "Image", "Matte", 0, 0) { AssetId = asset.Id };
        var entry = new GraphAsset(Guid.NewGuid(), "Matte", new([input], [])) { Kind = GraphKind.Filter };
        var source = new ProjectFile(Path.Combine(fixture.Root, "Source.nvproj"), ProjectDocument.CreateDefault("Source") with
        {
            Graphs = [entry], Assets = [asset]
        });
        EffectPackage.Export(source, entry.Id, path, token: token);
        Assert.Contains(studio.Window.Commands, command => command.Id == "EffectPackageImport");
        Assert.Contains(studio.Window.Commands, command => command.Id == "EffectPackageExport");
        var cancelled = studio.ImportProjectFilesAsync([path], AssetFolders.Root);
        var preview = await Open(studio, cancelled, token);
        var files = Assert.IsType<EffectImportViewModel>(preview.DataContext).Rows;
        Assert.Equal(["Filter", "Image"], files.Select(file => file.Icon).Order());
        Assert.False(preview.FindControl<Button>("Update")!.IsVisible);
        preview.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await cancelled;
        Assert.Empty(studio.Document.Graphs);
        var import = studio.ImportProjectFilesAsync([path], AssetFolders.Root);
        Click(await Open(studio, import, token), "Import");
        await import;
        var graph = Assert.Single(studio.Document.Graphs);
        var media = Assert.Single(studio.Document.Assets);
        var file = studio.File!;
        var graphFile = AssetDisk.Resolve(file.DirectoryPath, graph.Path);
        var textureFile = AssetCatalog.Resolve(file, media);
        Assert.Equal(media.Id, Assert.Single(graph.Graph.Nodes).AssetId);
        Assert.True(File.Exists(textureFile + ".meta"));
        Assert.True(File.Exists(graphFile + ".meta"));
        var updated = entry with { Category = "Masks" };
        EffectPackage.Export(source with { Document = source.Document with { Graphs = [updated] } }, entry.Id, path,
            overwrite: true, token: token);
        var replace = studio.ImportProjectFilesAsync([path], AssetFolders.Root);
        var confirm = await Open(studio, replace, token);
        Assert.True(Assert.IsType<EffectImportViewModel>(confirm.DataContext).CanReuse);
        Click(confirm, "Reuse");
        Click(confirm, "Update");
        await replace;
        Assert.Equal("Masks", ProjectStore.Open(file.Path).Document.Graphs.Single().Category);
        Assert.Equal(media.Id, Assert.Single(studio.Document.Assets).Id);
        File.Delete(path);
        File.Delete(image);
        await Execute(studio, "UndoProject");
        Assert.Equal("", ProjectStore.Open(file.Path).Document.Graphs.Single().Category);
        await Execute(studio, "UndoProject");
        Assert.Empty(studio.Document.Graphs);
        Assert.False(File.Exists(graphFile));
        Assert.False(File.Exists(textureFile + ".meta"));
        Assert.Empty(ProjectStore.Open(file.Path).Document.Assets);
        await Execute(studio, "RedoProject");
        await Execute(studio, "RedoProject");
        Assert.Equal(new byte[] { 1, 3, 5 }, await File.ReadAllBytesAsync(textureFile, token));
        var reopened = ProjectStore.Open(file.Path);
        Assert.Equal("Masks", reopened.Document.Graphs.Single().Category);
        Assert.Equal(graph.Id, reopened.Document.Graphs.Single().Id);
        Assert.False(TimelineFiles.HasExternalChanges(reopened));
    }

    [AvaloniaFact]
    public async Task ReviewCannotCommitAfterTheTargetWasEdited()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        var token = TestContext.Current.CancellationToken;
        var entry = new GraphAsset(Guid.NewGuid(), "Original", new([], [])) { Kind = GraphKind.Filter };
        var path = Path.Combine(fixture.Root, "Original.nveffect");
        EffectPackage.Export(studio.File! with { Document = studio.Document with { Graphs = [entry] } }, entry.Id, path,
            token: token);
        var review = EffectPackage.Open(path, token).Review(studio.File!, token: token);
        studio.Edit(studio.Document with { Name = "Edited" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => studio.PublishEffectPackageAsync(review, false, false));
        Assert.Equal("Edited", studio.Document.Name);
        Assert.Empty(ProjectStore.Open(studio.File!.Path).Document.Graphs);
    }

    private static async Task<EffectImportWindow> Open(StudioController studio, Task task, CancellationToken token)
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
        return Assert.IsType<EffectImportWindow>(Assert.Single(studio.Window.OwnedWindows));
    }

    private static Task Execute(StudioController studio, string id) =>
        Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(item => item.Id == id).Command).ExecuteAsync(null);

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
