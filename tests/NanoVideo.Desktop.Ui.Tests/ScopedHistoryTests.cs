using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ScopedHistoryTests
{
    [AvaloniaFact]
    public Task RefocusingPropertiesAndDetachedEffectsAfterAnImportRestoresTheTimelineUndoAndRedo() =>
        WithStudio(async (studio, image) =>
        {
            var window = studio.Window;
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var effects = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 4)
            {
                Text = new("First"), Effects = [new(Guid.NewGuid(), Guid.Empty)]
            };
            var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
            studio.Edit(studio.Document with { Sequence = new() { Tracks = [track] } });
            editor.Select(new(track.Id, clip.Id));
            editor.ChangeText(clip.Id, "Second");
            var asset = Assert.Single(await studio.ImportMediaAsync([image], true));
            Render(window);
            AssertHistoryScope(window, true);
            Assert.True(InspectorButton(primary, "InspectorPin").Focus());
            AssertHistoryScope(window, false);
            await Execute(studio, "Undo");
            Assert.Equal("First", studio.Document.Sequence.Tracks.Single().Clips.Single().Text!.Content);
            Assert.Equal(asset.Id, Assert.Single(studio.Document.Assets).Id);

            studio.Edit(studio.Document with { Name = "Renamed" });
            AssertHistoryScope(window, true);
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            Assert.True(effects.GetVisualDescendants().OfType<CheckBox>().First().Focus());
            AssertHistoryScope(window, false);
            await Execute(studio, "Redo");
            Assert.Equal("Second", studio.Document.Sequence.Tracks.Single().Clips.Single().Text!.Content);
            Assert.Equal("Renamed", studio.Document.Name);
            Assert.Equal(asset.Id, Assert.Single(studio.Document.Assets).Id);
        });

    [AvaloniaFact]
    public Task MainAndPinnedInspectorsUseTheHistoryOfTheirOwnTarget()
        => WithStudio(async (studio, _) =>
        {
            var window = studio.Window;
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            editor.InsertLayer(ClipKind.Text);
            var clip = editor.Selection;
            await studio.ResourceCommandAsync("NewStyle", null);
            Render(window);
            var shared = Assert.Single(studio.Document.Resources, r => r.Extension == ".nvstyle");
            bool Italic() => JsonSerializer.Deserialize<TextStyleAsset>(
                studio.Document.Resources.Single(r => r.Id == shared.Id).Source)!.Style.Italic;
            InspectorButton(primary, "StyleItalic").Command!.Execute(null);
            Assert.True(Italic());
            Render(window);
            InspectorButton(primary, "InspectorPin").Command!.Execute(null);
            var resource = Assert.Single(window.Workbench.Inspectors);
            var original = studio.Document.Width;
            studio.Edit(studio.Document with { Width = 720 });
            Render(window);
            AssertHistoryScope(window, false);
            Assert.True(InspectorButton(primary, "InspectorPin").Focus());
            AssertHistoryScope(window, true);
            await Execute(studio, "Undo");
            Assert.False(Italic());
            Assert.Equal(720, studio.Document.Width);

            editor.Select(default);
            editor.Select(clip);
            Render(window);
            InspectorButton(primary, "InspectorPin").Command!.Execute(null);
            var instance = window.Workbench.Inspectors.Last();
            Render(window);
            Assert.True(InspectorButton(instance.Body, "InspectorUnpin").Focus());
            AssertHistoryScope(window, false);
            await Execute(studio, "Undo");
            Assert.Equal(original, studio.Document.Width);
            Render(window);
            Assert.True(InspectorButton(resource.Body, "InspectorUnpin").Focus());
            AssertHistoryScope(window, true);
            await Execute(studio, "Redo");
            Assert.True(Italic());
            Assert.Equal(original, studio.Document.Width);
            Render(window);
            Assert.True(InspectorButton(instance.Body, "InspectorUnpin").Focus());
            AssertHistoryScope(window, false);
            await Execute(studio, "Redo");
            Assert.Equal(720, studio.Document.Width);
            Assert.True(Italic());
        });

    private static Button InspectorButton(Control panel, string name) =>
        panel.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);

    private static void AssertHistoryScope(MainWindow window, bool project)
    {
        foreach (var id in new[] { "Undo", "Redo" })
        {
            var command = window.Commands.Single(item => item.Id == id).Command;
            var button = window.GetVisualDescendants().OfType<Button>().Single(item => item.Command == command);
            Assert.Contains(UiLanguage.Get(project ? "Panel.Assets" : "Panel.Timeline"), AutomationProperties.GetName(button));
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        foreach (var host in window.OwnedWindows.Prepend(window))
        {
            host.UpdateLayout();
            using var frame = host.CaptureRenderedFrame();
        }
    }

    [AvaloniaFact]
    public Task CopiedFileDropAndPlacementKeepEarlierTitleEdits() =>
        WithStudio(async (studio, image) =>
        {
            var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 4) { Text = new("First") };
            var track = new Track(Guid.NewGuid(), "Text", TrackKind.Standard) { Clips = [title] };
            studio.Edit(studio.Document with { Sequence = new() { Tracks = [track] } });
            var edited = title with { Text = title.Text! with { Content = "Second" } };
            studio.Edit(studio.Document with { Sequence = new() { Tracks = [track with { Clips = [edited] }] } });
            await studio.PlaceAsync(null, 1, new(null, null, [image]));
            var asset = Assert.Single(studio.Document.Assets);
            var copy = AssetCatalog.Resolve(studio.File!, asset);
            Assert.NotEqual(image, copy);
            await Execute(studio, "Undo");
            Assert.Equal("Second", Title());
            Assert.Single(studio.Document.Sequence.Tracks);
            await Execute(studio, "Undo");
            Assert.Equal("First", Title());
            Assert.Equal(asset.Id, Assert.Single(studio.Document.Assets).Id);
            Assert.True(File.Exists(copy));
            Assert.True(File.Exists(copy + ".meta"));
            await Execute(studio, "Redo");
            await Execute(studio, "Redo");
            Assert.Equal("Second", Title());
            Assert.Equal(2, studio.Document.Sequence.Tracks.Length);
            Assert.Single(studio.Document.Assets);

            string Title() => studio.Document.Sequence.Tracks.Single(t => t.Id == track.Id).Clips[0].Text!.Content;
        });

    [AvaloniaFact]
    public Task DrawReferenceAddedAfterImportBlocksUndoWithoutMovingTheOriginalOrTheCopy() =>
        WithStudio(async (studio, image) =>
        {
            var decal = new ScriptAsset(Guid.NewGuid(), "Draw", "Decal",
                "return new DrawCommand(0, 0, 2, 2, 1);", []);
            studio.Edit(studio.Document with { Scripts = [decal] });
            var script = AssetDisk.Resolve(studio.File!.DirectoryPath, Assert.Single(studio.Document.Scripts).Path!);
            var source = File.ReadAllText(script);
            var media = Assert.Single(await studio.ImportMediaAsync([image], true));
            var path = AssetCatalog.Resolve(studio.File!, media);
            File.WriteAllText(script, $"// @resource {media.Id}\n" + source);
            await studio.RefreshAssetsAsync();
            Assert.Contains(media.Id, ResourceReferences.DrawDependencies(studio.Document, decal.Id));
            var undo = Execute(studio, "UndoProject");
            while (studio.Window.OwnedWindows.Count == 0 && !undo.IsCompleted)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            Assert.Single(studio.Window.OwnedWindows).Close(1);
            await undo;
            Assert.Equal(media.Id, Assert.Single(studio.Document.Assets).Id);
            Assert.Equal(File.ReadAllBytes(image), File.ReadAllBytes(path));
            Assert.True(File.Exists(path + ".meta"));
            File.WriteAllText(script, source);
            await studio.RefreshAssetsAsync();
            Assert.Empty(ResourceReferences.DrawDependencies(studio.Document, decal.Id));
            await Execute(studio, "UndoProject");
            Assert.Empty(studio.Document.Assets);
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(image));
        });

    [AvaloniaFact]
    public Task ProjectImportUndoPreservesOtherEditsAndNeverRemovesTheExternalOriginal() =>
        WithStudio(async (studio, image) =>
        {
            var media = await studio.ImportMediaAsync([image], true);
            var asset = Assert.Single(media);
            var copy = AssetCatalog.Resolve(studio.File!, asset);
            studio.Edit(studio.Document with { Width = 800 });
            await Execute(studio, "UndoProject");
            Assert.Empty(studio.Document.Assets);
            Assert.True(File.Exists(image));
            Assert.False(File.Exists(copy));
            Assert.False(File.Exists(copy + ".meta"));
            Assert.Equal(800, studio.Document.Width);
            File.WriteAllText(image, "changed");
            await Execute(studio, "RedoProject");
            Assert.Equal(asset.Id, Assert.Single(studio.Document.Assets).Id);
            Assert.Equal(800, studio.Document.Width);
            Assert.NotEqual(File.ReadAllBytes(image), File.ReadAllBytes(copy));
            Assert.True(File.Exists(copy + ".meta"));
        });

    [AvaloniaFact]
    public Task ProjectHistoryAcrossTimelinesDoesNotRestoreOldCanvasOrSharedPaths() =>
        WithStudio(async (studio, image) =>
        {
            var media = await studio.ImportMediaAsync([image], true);
            var original = studio.Document.TimelineId;
            var panel = Assert.IsType<AssetTreeView>(studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
            studio.Edit(studio.Document with { Width = 640 });
            panel.Model.Rename(panel.Model.Find(media[0].Id)!, "Lake.png");
            studio.ActivateTimeline(TimelineFiles.Create(studio.Document, "Second"));
            var second = studio.Document.TimelineId;
            studio.Edit(studio.Document with { Height = 720 });
            await Execute(studio, "UndoProject");
            Assert.Equal(second, studio.Document.TimelineId);
            Assert.Equal(720, studio.Document.Height);
            Assert.Equal(Path.GetFileName(image), studio.Document.Assets.Single().Name);
            await Execute(studio, "RedoProject");
            Assert.Equal("Lake.png", studio.Document.Assets.Single().Name);
            await studio.SwitchTimelineAsync(original);
            Assert.Equal(640, studio.Document.Width);
            await Execute(studio, "Undo");
            Assert.Equal(1920, studio.Document.Width);
            Assert.Equal("Lake.png", studio.Document.Assets.Single().Name);
            Assert.Equal(720, studio.Document.Timelines.Single(t => t.Id == second).Height);
        });

    [AvaloniaFact]
    public Task RelinkKeepsExactlyOneOwnedCopyWithTheSameIdThroughUndoAndRefresh() =>
        WithStudio(async (studio, image) =>
        {
            var first = Assert.Single(await studio.ImportMediaAsync([image], true));
            var prior = AssetCatalog.Resolve(studio.File!, first);
            var external = Path.Combine(Path.GetDirectoryName(image)!, "sky.png");
            File.Copy(image, external);
            await studio.RelinkMediaAsync(studio.File!, first, external);
            var replacement = Assert.Single(studio.Document.Assets);
            Assert.Equal(first.Id, replacement.Id);
            var current = AssetCatalog.Resolve(studio.File!, replacement);
            Assert.NotEqual(prior, current);
            Check(current, prior);
            await Execute(studio, "UndoProject");
            Check(prior, current);
            await Execute(studio, "RedoProject");
            Check(current, prior);
            Assert.True(File.Exists(external));
            Assert.True(File.Exists(image));

            void Check(string active, string backup)
            {
                Assert.True(File.Exists(active));
                Assert.True(File.Exists(active + ".meta"));
                Assert.False(File.Exists(backup));
                Assert.False(File.Exists(backup + ".meta"));
                var refreshed = AssetDatabase.Refresh(studio.File!, reloadDocuments: false);
                var media = Assert.Single(refreshed.Document.Assets);
                Assert.Equal(first.Id, media.Id);
                Assert.Equal(active, AssetCatalog.Resolve(refreshed, media));
            }
        });

    [AvaloniaFact]
    public Task InUseImportAndExternallyEditedFilesAreProtectedWithoutLosingHistory() =>
        WithStudio(async (studio, image) =>
        {
            await studio.PlaceAsync(null, 0, new(null, null, [image]));
            var asset = Assert.Single(studio.Document.Assets);
            var path = AssetCatalog.Resolve(studio.File!, asset);
            var contents = File.ReadAllBytes(path);
            var stamp = File.GetLastWriteTimeUtc(path);
            await Rejected();
            await Execute(studio, "Undo");
            File.AppendAllText(path, "changed");
            await Rejected();
            Assert.NotEqual(contents, File.ReadAllBytes(path));
            File.WriteAllBytes(path, contents);
            File.SetLastWriteTimeUtc(path, stamp);
            await Execute(studio, "UndoProject");
            Assert.Empty(studio.Document.Assets);
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(image));

            async Task Rejected()
            {
                var command = Execute(studio, "UndoProject");
                Assert.Single(studio.Window.OwnedWindows).Close(1);
                await command;
                Assert.Equal(asset, Assert.Single(studio.Document.Assets));
                Assert.True(File.Exists(path));
            }
        });

    [AvaloniaFact]
    public Task StructuralHistorySurvivesSaveSwitchAndRedoWithoutRewritingUnrelatedEdits() =>
        WithStudio(async (studio, _) =>
        {
            var initial = studio.Document.TimelineId;
            studio.Edit(studio.Document with { Width = 1280 });
            var next = TimelineFiles.Create(studio.Document, "Intro");
            var intro = next.TimelineId;
            next = TimelineFiles.Select(next, initial) with { Width = 1080 };
            await studio.CommitStructureAsync(next, "DuplicateTimeline");
            var file = studio.File!;
            var path = Path.Combine(file.DirectoryPath, "Assets", "Intro.nvtimeline");
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(1080, ProjectStore.Open(file.Path).Document.Width);
            await studio.SwitchTimelineAsync(intro);
            await studio.SwitchTimelineAsync(initial);
            await Execute(studio, "Save");
            await Execute(studio, "UndoProject");
            Assert.Equal(initial, studio.Document.TimelineId);
            Assert.False(File.Exists(path));
            Assert.Single(ProjectStore.Open(file.Path).Document.Timelines);
            Assert.Equal(1280, studio.Document.Width);
            await Execute(studio, "Undo");
            Assert.Equal(1920, studio.Document.Width);
            await Execute(studio, "Redo");
            Assert.Equal(1280, studio.Document.Width);
            await Execute(studio, "RedoProject");
            Assert.Equal(1080, studio.Document.Width);
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(2, ProjectStore.Open(file.Path).Document.Timelines.Length);
            await Execute(studio, "Undo");
            Assert.Equal(1080, studio.Document.Width);
        });

    [AvaloniaFact]
    public Task ExternalEditsToGeneratedFilesBlockRemovalEvenWithMatchingTimestamp() =>
        WithStudio(async (studio, _) =>
        {
            await studio.CommitStructureAsync(TimelineFiles.Create(studio.Document, "Intro"), "NewTimeline");
            var path = Path.Combine(studio.File!.DirectoryPath, "Assets", "Intro.nvtimeline");
            var bytes = File.ReadAllBytes(path);
            var modified = File.GetLastWriteTimeUtc(path);
            var edited = File.ReadAllText(path).Replace("Intro", "Other");
            File.WriteAllText(path, edited);
            File.SetLastWriteTimeUtc(path, modified);
            var command = Execute(studio, "UndoProject");
            while (studio.Window.OwnedWindows.Count == 0 && !command.IsCompleted)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            Assert.Single(studio.Window.OwnedWindows).Close(1);
            await command;
            Assert.Equal(edited, File.ReadAllText(path));
            File.WriteAllBytes(path, bytes);
            studio.Edit(studio.Document with { Width = 1728 });
            await Execute(studio, "UndoProject");
            Assert.False(File.Exists(path));
            Assert.Equal(1728, ProjectStore.Open(studio.File.Path).Document.Width);
        });

    private static Task Execute(StudioController studio, string id) =>
        Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(item => item.Id == id).Command)
            .ExecuteAsync(null);

    private static async Task WithStudio(Func<StudioController, string, Task> run)
    {
        var root = Directory.CreateTempSubdirectory("nv-scoped-history-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Demo"));
        try
        {
            var path = Path.Combine(root.FullName, "input.png");
            using var image = new RenderTargetBitmap(new(4, 4));
            image.Save(path, PngBitmapEncoderOptions.Default);
            studio.Attach(file);
            window.Show();
            await run(studio, path);
        }
        finally
        {
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }
}
