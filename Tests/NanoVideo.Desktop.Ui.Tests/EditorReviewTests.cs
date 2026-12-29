using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class EditorReviewTests
{
    [AvaloniaFact]
    public async Task ChapterToolRequiresTrustAndReviewThenOneUndoAndRedoRestoresTwelveEditableClips()
    {
        var root = Directory.CreateTempSubdirectory("nv-tool-review-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        var key = Guid.NewGuid();
        var script = new ScriptAsset(key, "Code", "Chapters", ScriptLanguage.CreateClass("EditorTool", "Chapters", key), [])
        {
            Path = "Assets/Design/Chapters.cs"
        };
        var track = new Track(Guid.NewGuid(), "Composition", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "Backdrop", ClipKind.Shape, 0, 36) { Shape = new() }]
        };
        var chapters = Enumerable.Range(1, 12).Select(i => new TimelineMarker(Guid.NewGuid(),
            $"Chapter {i}", (i - 1) * 3, MarkerKind.Chapter)).ToArray();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Chapters", 320, 180, new(60))
            {
                Scripts = [script], Sequence = new() { Tracks = [track], Markers = chapters }
            });
            studio.Attach(file);
            window.Show();
            var original = studio.Document;
            var assets = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
            assets.SelectScript(key);
            Assert.Contains(assets.CreateContextMenu().Items.OfType<MenuItem>(),
                item => Equals(item.Header, UiLanguage.Get("EditorToolRun")) && item.IsEnabled);
            var refused = studio.ResourceCommandAsync("RunTool", key);
            Assert.Single(window.OwnedWindows).Close(1);
            await refused;
            Assert.Same(original, studio.Document);

            var trust = new ScriptTrust();
            trust.Open(root.FullName, file.Path);
            trust.Grant(true);
            studio.Attach(file);
            original = studio.Document;
            async Task<EditorReviewWindow> Review(Task running)
            {
                while (true)
                {
                    if (window.OwnedWindows.OfType<EditorReviewWindow>().FirstOrDefault() is { } review)
                    {
                        return review;
                    }
                    if (running.IsCompleted)
                    {
                        await running;
                        Assert.Fail("Review was not opened.");
                    }
                    await Task.Delay(10, timeout.Token);
                }
            }

            var first = studio.ResourceCommandAsync("RunTool", key);
            var cancel = await Review(first);
            var model = Assert.IsType<EditorReviewViewModel>(cancel.DataContext);
            Assert.Equal(13, model.Items.Length);
            Assert.Same(original, studio.Document);
            model.Selected = model.Items.Last();
            while (model.Loading)
            {
                await Task.Delay(10, timeout.Token);
            }
            Assert.Null(model.Error);
            Assert.NotNull(model.Image);
            Assert.Equal(33.5, model.Seconds);
            cancel.CancelReview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await first;
            Assert.Same(original, studio.Document);

            var second = studio.ResourceCommandAsync("RunTool", key);
            var apply = await Review(second);
            apply.ApplyReview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await second;
            var titles = studio.Document.Sequence.Tracks.Last().Clips;
            Assert.Equal(chapters.Select(m => m.Name), titles.Select(clip => clip.Text!.Content));
            Assert.All(titles, clip => Assert.Equal(2, Assert.Single(clip.Curves).Keys.Length));
            async Task Invoke(string key) => await Assert.IsAssignableFrom<IAsyncRelayCommand>(
                window.Commands.Single(c => c.Id == key).Command).ExecuteAsync(null);
            await Invoke("Undo");
            Assert.Single(studio.Document.Sequence.Tracks);
            await Invoke("Redo");
            Assert.Equal(titles.Select(c => c.Id), studio.Document.Sequence.Tracks.Last().Clips.Select(c => c.Id));
            await Invoke("Undo");
            var stale = studio.ResourceCommandAsync("RunTool", key);
            var proposed = await Review(stale);
            studio.Edit(studio.Document with { Width = 384 });
            proposed.ApplyReview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => stale);
            Assert.Equal(UiLanguage.Get("ScriptEditorToolStale"), error.Message);
            Assert.Single(studio.Document.Sequence.Tracks);
            Assert.Equal(384, studio.Document.Width);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray())
            {
                child.Close();
            }
            studio.Attach(ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Blank")));
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }
}
