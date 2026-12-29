using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ScopedHistoryTests
{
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
