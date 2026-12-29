using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetTaskTests
{
    [AvaloniaFact]
    public Task CancellingBatchImportRollsBackCopiesBeforeReleasingTheEditor() =>
        WithProjectAsync(async (studio, host, root) =>
        {
            var paths = new[] { Path.Combine(root, "first.png"), Path.Combine(root, "second.png") };
            foreach (var path in paths)
            {
                File.WriteAllText(path, "image");
            }
            var snapshot = studio.File!;
            var locked = false;
            host.Tasks.Changed += CancelSecondFile;
            try
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    studio.ImportMediaAsync(paths, true, link: false));
            }
            finally
            {
                host.Tasks.Changed -= CancelSecondFile;
            }
            Assert.True(locked);
            Assert.False(studio.Operations.IsEditingRestricted);
            Assert.Same(snapshot, studio.File);
            Assert.All(paths, path => Assert.True(File.Exists(path)));
            Assert.Empty(Directory.GetFiles(snapshot.DirectoryPath, "*.png", SearchOption.AllDirectories));
            var task = Assert.Single(host.Tasks.GetSnapshots(), item => item.Name == "Tasks.ImportMedia");
            Assert.Equal(StudioTaskState.Cancelled, task.State);
            Assert.Equal(0.5, task.Progress.Fraction);

            void CancelSecondFile(object? sender, EventArgs args)
            {
                var current = host.Tasks.GetSnapshots().FirstOrDefault(item =>
                    item.Name == "Tasks.ImportMedia" && item.CanCancel && item.Progress.Completed is 1);
                if (current is not null)
                {
                    locked = studio.Operations.IsEditingRestricted;
                    host.Tasks.RequestCancel(current.Id);
                }
            }
        });

    [AvaloniaFact]
    public Task MultipleProjectImagesDropAsOneContiguousTimelineEdit() =>
        WithProjectAsync(async (studio, host, root) =>
        {
            var paths = new[] { Path.Combine(root, "a.png"), Path.Combine(root, "b.png") };
            using var image = new RenderTargetBitmap(new(4, 4));
            foreach (var path in paths)
            {
                image.Save(path, PngBitmapEncoderOptions.Default);
            }
            var media = await studio.ImportMediaAsync(paths, true);
            await studio.PlaceAsync(null, 1, new(media, null, []));
            var track = Assert.Single(studio.Document.Sequence.Tracks);
            Assert.Equal(media.Select(item => item.Id), track.Clips.Select(clip => clip.AssetId!.Value));
            Assert.Equal(1, track.Clips[0].Start);
            Assert.Equal(track.Clips[0].End, track.Clips[1].Start);
            Assert.Single(host.Tasks.GetSnapshots(), item => item.Name == "Tasks.ReadMedia");
        });

    [AvaloniaFact]
    public Task UndoAfterExternalTimelineDropKeepsTheImportedFileAndCanRedoThePlacement() =>
        WithProjectAsync(async (studio, host, root) =>
        {
            host.Configure(host.Settings with { LinkOther = false });
            var path = Path.Combine(root, "import.png");
            using var image = new RenderTargetBitmap(new(4, 4));
            image.Save(path, PngBitmapEncoderOptions.Default);
            await studio.PlaceAsync(null, 1, new(null, null, [path]));
            var asset = Assert.Single(studio.Document.Assets);
            var copy = AssetCatalog.Resolve(studio.File!, asset);
            Assert.NotEqual(path, copy);
            await Command("Undo");
            Assert.Empty(studio.Document.Sequence.Tracks);
            Assert.Equal(asset, Assert.Single(studio.Document.Assets));
            Assert.True(File.Exists(copy));
            Assert.True(File.Exists(copy + ".meta"));
            await Command("Redo");
            Assert.Equal(asset.Id, Assert.Single(Assert.Single(studio.Document.Sequence.Tracks).Clips).AssetId);

            Task Command(string id) => Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(item => item.Id == id).Command)
                .ExecuteAsync(null);
        });

    [AvaloniaFact]
    public Task TimelineDropReadsMediaInsideOneImportWithOneExecutionSlot() =>
        WithProjectAsync(async (studio, host, root) =>
        {
            var path = Path.Combine(root, "cover.png");
            using var image = new RenderTargetBitmap(new(4, 4));
            image.Save(path, PngBitmapEncoderOptions.Default);
            await studio.PlaceAsync(null, 1, new(null, null, [path]))
                .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var asset = Assert.Single(studio.Document.Assets);
            var track = Assert.Single(studio.Document.Sequence.Tracks);
            Assert.Equal(asset.Id, Assert.Single(track.Clips).AssetId);
            var import = Assert.Single(host.Tasks.GetSnapshots(), item => item.Name == "Tasks.ImportMedia");
            Assert.Equal(StudioTaskState.Succeeded, import.State);
            Assert.Equal("Tasks.ReadMedia", import.Progress.Stage);
            Assert.DoesNotContain(host.Tasks.GetSnapshots(), item => item.Name == "Tasks.ReadMedia");
        });

    private static async Task WithProjectAsync(Func<StudioController, StudioHost, string, Task> test)
    {
        var root = Directory.CreateTempSubdirectory("nv-asset-task-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Tasks.MaximumConcurrentTasks = 1;
        var studio = new StudioController(window, host);
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("导入"));
        try
        {
            studio.Attach(file);
            window.Show();
            await studio.InspectAssetsAsync();
            await test(studio, host, root.FullName);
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
