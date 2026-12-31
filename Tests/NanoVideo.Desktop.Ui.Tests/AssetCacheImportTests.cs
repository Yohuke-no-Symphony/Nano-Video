using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetCacheImportTests
{
    [AvaloniaFact]
    public async Task RefreshCommandDoesNotIndexUnchangedFilesOrReplaceLocalEdits()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        await DrainAsync(studio);
        var tree = Assert.IsType<AssetTreeView>(studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        var project = ScriptWorkspace.ProjectPath(studio.File!);
        File.Delete(project);
        await CheckAsync();
        Assert.True(File.Exists(project));

        studio.Edit(studio.Document with { Width = studio.Document.Width + 1 });
        await DrainAsync(studio);
        await CheckAsync();
        Assert.True(studio.Modified);

        async Task CheckAsync()
        {
            var file = studio.File!;
            var row = tree.Model.Find(studio.Document.TimelineId);
            var revision = studio.Revision;
            await CommandAsync(studio, "Refresh");
            await DrainAsync(studio);
            Assert.DoesNotContain(fixture.Host.Tasks.GetSnapshots(), task => task.Name == "Tasks.RefreshAssets");
            Assert.Same(file, studio.File);
            Assert.Same(row, tree.Model.Find(studio.Document.TimelineId));
            Assert.Equal(revision, studio.Revision);
        }
    }

    [AvaloniaFact]
    public async Task RefreshFindsUnindexedFilesAndDoesNotRescanItsOwnMetadata()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        fixture.Host.Configure(fixture.Host.Settings with { AutoRefreshAssets = false });
        await DrainAsync(studio);
        var file = studio.File!;
        var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "Shaders"));
        var path = Path.Combine(folder.FullName, "external.hlsli");
        File.WriteAllText(path, "first");
        studio.Attach(file);
        await DrainAsync(studio);
        await CommandAsync(studio, "Refresh");
        await DrainAsync(studio);
        Assert.Equal("first", Assert.Single(studio.Document.Resources).Source);
        Assert.True(File.Exists(path + ".meta"));
        Assert.True(File.Exists(folder.FullName + ".meta"));
        var revision = studio.Revision;
        await CommandAsync(studio, "Refresh");
        Assert.Equal(revision, studio.Revision);
        await CommandAsync(studio, "Save");

        var saved = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "other");
        File.SetLastWriteTimeUtc(path, saved);
        await CommandAsync(studio, "Refresh");
        Assert.Equal("other", Assert.Single(studio.Document.Resources).Source);
        await CommandAsync(studio, "Save");
        File.Delete(path);
        await studio.InspectAssetsAsync();
        Assert.True(studio.HasPendingRefresh);
        await CommandAsync(studio, "Refresh");
        Assert.True(Assert.Single(studio.Document.Resources).Missing);
        revision = studio.Revision;
        await CommandAsync(studio, "Refresh");
        Assert.Equal(revision, studio.Revision);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshReadsExternalScriptEditsWithUnchangedSizeAndTimestamp(bool onActivation)
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public class Helper {}", [])
        {
            Path = "Assets/Helper.cs"
        };
        await using var fixture = new McpStudioFixture(ProjectDocument.CreateDefault("Code") with { Scripts = [script] });
        var studio = fixture.Studio;
        fixture.Host.Configure(fixture.Host.Settings with { AutoRefreshAssets = onActivation });
        await DrainAsync(studio);
        var path = Path.Combine(studio.File!.DirectoryPath, script.Path);
        var revision = studio.Revision;
        await Refresh();
        Assert.Equal(revision, studio.Revision);
        var saved = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "public class Edited {}");
        File.SetLastWriteTimeUtc(path, saved);
        await Refresh();
        Assert.Equal("public class Edited {}", Assert.Single(studio.Document.Scripts).Source);

        Task Refresh() => onActivation ? studio.InspectAssetsAsync(onActivation: true) : CommandAsync(studio, "Refresh");
    }

    [AvaloniaFact]
    public async Task WithoutMediaOpeningSavingAndRefreshingUpdateDiskRecords()
    {
        await using var fixture = new McpStudioFixture();
        var studio = fixture.Studio;
        await DrainAsync(studio);
        var timeline = Record(studio, studio.Document.TimelineId);
        Assert.True(File.Exists(timeline));
        var original = File.ReadAllBytes(timeline);
        studio.Edit(studio.Document with { Width = studio.Document.Width + 10 });
        await DrainAsync(studio);
        Assert.Equal(original, File.ReadAllBytes(timeline));
        await CommandAsync(studio, "Save");
        await DrainAsync(studio);
        Assert.NotEqual(original, File.ReadAllBytes(timeline));

        var path = Path.Combine(studio.File!.DirectoryPath, "Assets", "Settings.txt");
        File.WriteAllText(path, "first");
        await studio.InspectAssetsAsync(onActivation: true);
        await DrainAsync(studio);
        var settings = Record(studio, Assert.Single(studio.Document.Resources).Id);
        var content = File.ReadAllBytes(settings);
        File.WriteAllText(path, "second");
        await studio.InspectAssetsAsync(onActivation: true);
        await DrainAsync(studio);
        Assert.NotEqual(content, File.ReadAllBytes(settings));
    }

    [AvaloniaFact]
    public async Task ContextMenuForcesOnlySelectedFilesOrFolderAndPreservesEdits()
    {
        var project = ProjectDocument.CreateDefault("Folders") with { Graphs = [Subgraphs.Create("Child")] };
        await using var fixture = new McpStudioFixture(project);
        var studio = fixture.Studio;
        var directory = Directory.CreateDirectory(Path.Combine(studio.File!.DirectoryPath, "Assets", "Text", "Nested"));
        File.WriteAllText(Path.Combine(directory.FullName, "Lines.txt"), "lines");
        await studio.RefreshAssetsAsync();
        await DrainAsync(studio);
        var folder = studio.Document.Folders.Single(f => f.Name == "Text");
        var graph = Assert.Single(studio.Document.Graphs);
        var ids = new[] { studio.Document.TimelineId, graph.Id, folder.Id, Assert.Single(studio.Document.Resources).Id };
        var old = DateTime.UnixEpoch.AddYears(45);
        var width = studio.Document.Width + 1;
        studio.Edit(studio.Document with { Width = width });
        foreach (var id in ids.Take(3))
        {
            foreach (var item in ids)
            {
                File.SetLastWriteTimeUtc(Record(studio, item), old);
            }
            Reimport(studio, id);
            await WaitAsync(() => File.GetLastWriteTimeUtc(Record(studio, id)) != old);
            await DrainAsync(studio);
            foreach (var item in ids)
            {
                Assert.Equal(item == id || id == folder.Id && item == ids[3],
                    File.GetLastWriteTimeUtc(Record(studio, item)) != old);
            }
            Assert.Equal(width, studio.Document.Width);
            Assert.True(studio.Modified);
        }
    }

    [AvaloniaFact]
    public async Task ReimportAllRecreatesIdeAndScriptCachesAndSingleScriptRebuildsWithOneSlot()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public class Helper {}", [])
        {
            Path = "Assets/Helper.cs"
        };
        await using var fixture = new McpStudioFixture(ProjectDocument.CreateDefault("OnlyCode") with { Scripts = [script] });
        var studio = fixture.Studio;
        fixture.Host.Tasks.MaximumConcurrentTasks = 1;
        await DrainAsync(studio);
        var directory = studio.File!.DirectoryPath;
        var cache = Path.Combine(directory, "Caches");
        Directory.Delete(cache, true);
        await CommandAsync(studio, "Asset.ReimportAll");
        await DrainAsync(studio);
        Assert.True(File.Exists(Record(studio, script.Id)));
        Assert.True(File.Exists(Record(studio, studio.Document.TimelineId)));
        Assert.True(File.Exists(Path.Combine(cache, "IDE", "Lib", "NanoVideo.Core.dll")));
        var assembly = Assert.Single(Directory.GetFiles(Path.Combine(cache, "ScriptAssemblies"), "Project.dll", SearchOption.AllDirectories));
        var old = DateTime.UnixEpoch.AddYears(45);
        File.SetLastWriteTimeUtc(assembly, old);
        Reimport(studio, script.Id);
        await WaitAsync(() => File.GetLastWriteTimeUtc(assembly) != old);
        await DrainAsync(studio);
        Assert.Equal(script.Source, File.ReadAllText(Path.Combine(directory, script.Path)));
    }

    private static string Record(StudioController studio, Guid id) =>
        Path.Combine(studio.File!.DirectoryPath, "Caches", "AssetDatabase", $"{id:N}.json");

    private static void Reimport(StudioController studio, Guid id)
    {
        var tree = Assert.IsType<AssetTreeView>(studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        tree.SelectResource(id);
        var menu = tree.CreateContextMenu();
        var command = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("Asset.Reimport")));
        command.Command!.Execute(null);
    }

    private static Task CommandAsync(StudioController studio, string id) =>
        Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(command => command.Id == id).Command)
            .ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    private static Task DrainAsync(StudioController studio) =>
        studio.Operations.DrainAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    private static async Task WaitAsync(Func<bool> check)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        while (!check())
        {
            await Task.Delay(10, deadline.Token);
        }
    }
}
