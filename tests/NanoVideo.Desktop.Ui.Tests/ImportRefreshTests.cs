using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using NanoVideo.Core.Assets;
using NanoVideo.Pipeline;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Tasks;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ImportRefreshTests
{
    [AvaloniaFact]
    public async Task IndexingRestrictsItsOwnWorkbenchWhilePreparationCanContinueInBackground()
    {
        var service = new StudioTaskService();
        var local = new StudioTaskScope(service, () => "local");
        using var model = new TaskCenterViewModel(service, local.Id);
        using var other = new TaskCenterViewModel(service, Guid.NewGuid());
        var overlay = new RefreshOverlay { DataContext = model };
        var progress = Assert.Single(overlay.GetLogicalDescendants().OfType<TaskProgressView>());
        Assert.False(overlay.IsVisible);
        await local.RunAsync("Tasks.RefreshAssets", context =>
        {
            context.ReportProgress(new("Tasks.IndexAssets", 1, 4, "Assets/One.png"));
            Assert.Equal(.25, model.RefreshTask!.Value);
            Assert.True(overlay.IsVisible);
            Assert.Same(model.RefreshTask, progress.DataContext);
            var cancel = Assert.Single(overlay.GetLogicalDescendants().OfType<Button>(),
                button => button.Command == model.RefreshTask.CancelCommand);
            Assert.True(cancel.IsVisible);
            Assert.True(model.IsEditingRestricted);
            Assert.False(model.CanBackground);
            Assert.Null(other.RefreshTask);
            Assert.False(other.IsEditingRestricted);
            context.EnterCommit();
            Assert.False(model.RefreshTask.CanCancel);
            Assert.False(cancel.IsVisible);
            return Task.CompletedTask;
        }, canCancel: true);
        await local.RunAsync("Tasks.PrepareAssets", _ =>
        {
            Assert.True(model.CanBackground);
            Assert.False(model.IsEditingRestricted);
            model.BackgroundCommand.Execute(null);
            Assert.Null(model.RefreshTask);
            Assert.Null(progress.DataContext);
            Assert.False(overlay.IsVisible);
            Assert.NotEmpty(model.CurrentTasks);
            return Task.CompletedTask;
        }, restrictEditing: false);
        await local.RunAsync("Tasks.CompileScripts", _ =>
        {
            Assert.True(model.IsCompiling);
            Assert.False(other.IsCompiling);
            Assert.Null(model.RefreshTask);
            return Task.CompletedTask;
        }, restrictEditing: false);
        Assert.False(model.IsCompiling);
    }

    [AvaloniaFact]
    public async Task CopyingMidiRebuildsChildrenAndRemapsReferencesInCopiedAssets()
    {
        var root = Directory.CreateTempSubdirectory();
        var token = TestContext.Current.CancellationToken;
        try
        {
            var file = ProjectCreationService.Create(root.FullName, new("Pulse", 64, 64, new(24)));
            var folder = Path.Combine(file.DirectoryPath, "Assets");
            File.WriteAllBytes(Path.Combine(folder, "Pulse.mid"),
                Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00"));
            file = AssetDatabase.Refresh(file);
            var parent = Assert.Single(file.Document.Assets);
            var first = await ProjectImports.PrepareAsync(file, null, false, token);
            Assert.Empty(first.Errors);
            file = file with { Document = first.Apply(file.Document) };
            var child = Assert.Single(file.Document.Assets, a => a.Origin?.ParentId == parent.Id);
            var data = DataAssetDocument.From(new { Score = new AssetRef<EventScoreAsset>(child.Id) }, "Config");
            File.WriteAllText(Path.Combine(folder, "Config.nvasset"), JsonSerializer.Serialize(data));
            file = AssetDatabase.Refresh(file);
            var config = Assert.Single(file.Document.Resources);
            var model = new AssetTreeViewModel();
            model.SetContext(file.Document, file);
            using var transfer = new AssetTransfer(file);
            var copy = transfer.Copy([model.Find(parent.Id)!, model.Find(config.Id)!], AssetFolders.Root, token);
            transfer.Accept();
            var duplicate = copy.Assets.Single(a => a.Origin is null && a.Id != parent.Id);
            var refresh = await ProjectImports.PrepareAsync(file with { Document = copy }, null, false, token);
            Assert.Empty(refresh.Errors);
            var updated = refresh.Apply(copy);
            var output = Assert.Single(updated.Assets, a => a.Origin?.ParentId == duplicate.Id);
            Assert.NotEqual(child.Id, output.Id);
            var source = updated.Resources.Single(r => r.Id != config.Id).Source;
            var copied = DataAssetDocument.Parse(source)!.Data.GetProperty("Score").GetProperty("Id").GetGuid();
            Assert.Equal(output.Id, copied);
            Assert.False(File.Exists(Path.Combine(file.DirectoryPath, output.Path + ".meta")));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void GeneratedChildrenExpandAndRevealInBothProjectLayouts()
    {
        var parent = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/Source.mid");
        var origin = new AssetOrigin(parent.Id, "notes", "Notes");
        var child = new ProjectAsset(origin.StableId(), AssetKind.Midi, "Assets/.nvimport-notes.nvasset") { Origin = origin };
        var project = ProjectDocument.CreateDefault("Scores") with { Assets = [child, parent] };
        foreach (var columns in new[] { false, true })
        {
            var tree = new AssetTreeViewModel { TwoColumns = columns };
            tree.SetContext(project, null);
            var source = tree.Find(parent.Id)!;
            Assert.True(source.HasOutputs);
            Assert.DoesNotContain(tree.Visible, item => item.Id == child.Id);
            tree.Toggle(source);
            var output = Assert.Single(tree.Visible, row => row.Id == child.Id);
            Assert.True(output.ReadOnly);
            Assert.Equal("Assets / Source.mid / Notes", tree.PathOf(output));
            tree.Toggle(source);
            tree.SelectResource(child.Id);
            Assert.Equal(child.Id, tree.Selected?.Id);
            tree.Search = "t:subasset";
            Assert.Contains(tree.Visible, row => row.Id == child.Id);
        }
    }
}
