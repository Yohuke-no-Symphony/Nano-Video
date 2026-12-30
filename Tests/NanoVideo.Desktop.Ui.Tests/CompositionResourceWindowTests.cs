using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Compositions;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class CompositionResourceWindowTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-resource-ui-");

    [AvaloniaFact]
    public async Task ExtractAndDetachOnlyCommitConfirmedFilesAndUndoAsOneStructure()
    {
        var clip = new Clip(Guid.NewGuid(), "Lower third", ClipKind.Shape, 1.25, 3) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [clip] };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Programme", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] }
        });
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        try
        {
            studio.Attach(file);
            window.Show();
            var panel = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content);
            var editor = Assert.IsType<PlaybackViewModel>(panel.DataContext).Editor;
            editor.Select(new(track.Id, clip.Id));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var inspector = Assert.IsType<ScrollViewer>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Body.Content);
            var menu = inspector.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorMenu");
            Assert.Contains(Assert.IsType<MenuFlyout>(menu.Flyout).Items.OfType<MenuItem>(), item => item.Name == "CompositionExtract");
            var task = studio.ExtractCompositionAsync();
            var dialog = await Open(studio, task);
            Assert.True(dialog.Model.CanCreate, dialog.Model.Message);
            Assert.Equal("Lower third", dialog.Model.Name);
            var title = dialog.FindControl<TextBox>("TitleField")!;
            title.Text = "../outside";
            await dialog.Model.Ready;
            Assert.False(dialog.Model.CanCreate);
            Assert.True(dialog.Model.HasMessage);
            title.Text = "Card";
            title.Text = "Intro";
            await dialog.Model.Ready;
            var path = Path.Combine(file.DirectoryPath, "Assets", "Intro.nvtimeline");
            Assert.False(File.Exists(path));
            Assert.Equal("Assets/Intro.nvtimeline", dialog.Model.Rows[0].Text);
            Click(dialog, "Create");
            await task;
            Assert.True(File.Exists(path));
            var instance = studio.Document.Sequence.Tracks[0].Clips[0];
            Assert.Equal(ClipKind.Composition, instance.Kind);
            Assert.Equal(file.Document.TimelineId, studio.Document.TimelineId);
            Assert.Equal(instance.Id, editor.Selection.ClipId);
            Assert.Equal(instance.CompositionId, ProjectStore.Open(file.Path).Document.Sequence.Tracks[0].Clips[0].CompositionId);
            var detach = studio.DetachCompositionAsync(instance.Id);
            var copy = await Open(studio, detach);
            Assert.True(copy.Model.IsCopy);
            copy.Model.Name = "Live";
            await copy.Model.Ready;
            Click(copy, "Create");
            await detach;
            var second = Path.Combine(file.DirectoryPath, "Assets", "Live.nvtimeline");
            Assert.True(File.Exists(second));
            var changed = studio.Document.Sequence.Tracks[0].Clips[0];
            Assert.Equal(instance.Id, changed.Id);
            Assert.NotEqual(instance.CompositionId, changed.CompositionId);
            await Execute(studio, "UndoProject");
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(second));
            Assert.Equal(instance.CompositionId, studio.Document.Sequence.Tracks[0].Clips[0].CompositionId);
            await Execute(studio, "UndoProject");
            Assert.False(File.Exists(path));
            Assert.Equal(clip.Id, studio.Document.Sequence.Tracks[0].Clips[0].Id);
            await Execute(studio, "RedoProject");
            await Execute(studio, "RedoProject");
            Assert.True(File.Exists(path));
            Assert.True(File.Exists(second));
            Assert.Equal(changed.CompositionId, ProjectStore.Open(file.Path).Document.Sequence.Tracks[0].Clips[0].CompositionId);
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.ToArray())
            {
                owned.Close();
            }
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ContextMenusRetainTheOriginalSelectionAndOnlyOfferDetachForOneInstance()
    {
        var first = new Clip(Guid.NewGuid(), "Title", ClipKind.Composition, 0, 2) { CompositionId = Guid.NewGuid() };
        var second = new Clip(Guid.NewGuid(), "Badge", ClipKind.Shape, 2, 2) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Scene", TrackKind.Standard) { Clips = [first, second] };
        var document = ProjectDocument.CreateDefault("Show") with { Sequence = new() { Tracks = [track] } };
        var playback = new PlaybackViewModel();
        var editor = playback.Editor;
        playback.Configure(document, 4);
        editor.Show(document);
        var board = new TimelineBoard(editor);
        var row = editor.Rows.First();
        Guid[]? requested = null;
        Guid? detached = null;
        editor.ExtractCompositionRequested += (_, selection) => requested = selection;
        editor.DetachCompositionRequested += id => detached = id;
        var single = board.CreateContextMenu(row, first, 1);
        single.Items.OfType<MenuItem>().Single(i => Equals(i.Header, UiLanguage.Get("CompositionDetach"))).Command!.Execute(null);
        Assert.Equal(first.Id, detached);
        editor.Select(new(track.Id, second.Id), extend: true);
        var multiple = board.CreateContextMenu(row, second, 2.5);
        Assert.DoesNotContain(multiple.Items.OfType<MenuItem>(), i => Equals(i.Header, UiLanguage.Get("CompositionDetach")));
        editor.Select(new(track.Id));
        multiple.Items.OfType<MenuItem>().Single(i => Equals(i.Header, UiLanguage.Get("CompositionExtract"))).Command!.Execute(null);
        Assert.NotNull(requested);
        Assert.Equal([first.Id, second.Id], requested);
        var entire = board.CreateContextMenu(row, null, 0);
        entire.Items.OfType<MenuItem>().Single(i => Equals(i.Header, UiLanguage.Get("CompositionExtract"))).Command!.Execute(null);
        Assert.Empty(requested);
    }

    [AvaloniaFact]
    public async Task DeepCopyAndProjectHistoryKeepGraphScriptAndTimelineTogether()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Light", "return 0.75;", [])
        {
            Path = "Assets/Light.cs"
        };
        var graph = new GraphAsset(Guid.NewGuid(), "Tint", new([script.AsNode()], []))
        {
            Kind = GraphKind.Filter, Path = "Assets/Tint.nvgraph"
        };
        var layer = new Clip(Guid.NewGuid(), "Title", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Effects = [new(Guid.NewGuid(), graph.Id)]
        };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Art", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [layer] }] },
            Scripts = [script], Graphs = [graph]
        });
        var instance = new Clip(Guid.NewGuid(), "Art", ClipKind.Composition, 0, 2) { CompositionId = file.Document.TimelineId };
        var outer = TimelineFiles.Create(file.Document, "Show") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [instance] }] }
        };
        var target = ProjectStore.Persist(file with { Document = outer });
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        try
        {
            studio.Attach(target);
            window.Show();
            var task = studio.DetachCompositionAsync(instance.Id);
            var dialog = await Open(studio, task);
            Assert.True(dialog.Model.CanCreate, dialog.Model.Message);
            var unrelated = Path.Combine(target.DirectoryPath, "Assets", "Light 2.cs");
            File.WriteAllText(unrelated, "// Occupied outside the editor.");
            dialog.Model.Deep = true;
            await dialog.Model.Ready;
            Assert.True(dialog.Model.CanCreate, dialog.Model.Message);
            var preview = dialog.Model.Plan!;
            Assert.Equal(3, preview.CreatedFiles.Length);
            Assert.Contains("Assets/Light 3.cs", preview.CreatedFiles);
            Assert.Equal("// Occupied outside the editor.", File.ReadAllText(unrelated));
            File.Delete(unrelated);
            Click(dialog, "Create");
            await task;
            var accepted = studio.Document;
            var copied = accepted.Scripts.Single(s => s.Id != script.Id);
            var created = new[]
            {
                accepted.Timelines.Single(t => t.Id == preview.TimelineId).Path,
                accepted.Graphs.Single(g => g.Id != graph.Id).Path, copied.Path!
            };
            Assert.Equal(created, preview.CreatedFiles);
            var bytes = created.ToDictionary(path => Path.Combine(target.DirectoryPath, path),
                path => File.ReadAllBytes(Path.Combine(target.DirectoryPath, path)));
            Assert.True(File.Exists(Path.Combine(target.DirectoryPath, copied.Path! + ".meta")));
            await Execute(studio, "UndoProject");
            Assert.All(bytes.Keys, path => Assert.False(File.Exists(path)));
            Assert.False(File.Exists(Path.Combine(target.DirectoryPath, copied.Path! + ".meta")));
            Assert.True(File.Exists(Path.Combine(target.DirectoryPath, script.Path!)));
            Assert.Single(ProjectStore.Open(target.Path).Document.Scripts);
            await Execute(studio, "RedoProject");
            Assert.All(bytes, pair => Assert.Equal(pair.Value, File.ReadAllBytes(pair.Key)));
            Assert.True(File.Exists(Path.Combine(target.DirectoryPath, copied.Path! + ".meta")));
            Assert.Equal(2, ProjectStore.Open(target.Path).Document.Scripts.Length);
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.ToArray())
            {
                owned.Close();
            }
            studio.Attach(target);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DeepCopyShowsNewFilesAndSharesOnlyTheActualExistingMedia()
    {
        var graph = new GraphAsset(Guid.NewGuid(), "Tint", new([], [])) { Path = "Assets/Tint.nvgraph", Kind = GraphKind.Filter };
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Lake.png", false);
        var layer = new Clip(Guid.NewGuid(), "Lake", ClipKind.Image, 0, 1)
        {
            AssetId = asset.Id, Effects = [new(Guid.NewGuid(), graph.Id)]
        };
        var source = TimelineFiles.Prepare(new("", ProjectDocument.CreateDefault("Art"))).Document with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [layer] }] },
            Assets = [asset], Graphs = [graph]
        };
        var item = new Clip(Guid.NewGuid(), "Art", ClipKind.Composition, 0, 1) { CompositionId = source.TimelineId };
        var parent = TimelineFiles.Create(source, "Show") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [item] }] }
        };
        var model = new CompositionResourceViewModel(parent, [], null, item.Id, "Assets");
        var window = new CompositionResourceWindow(model) { Width = 388, Height = 356 };
        try
        {
            window.Show();
            await model.Ready;
            Assert.Equal(["Lake.png"], model.Plan!.SharedMedia);
            Assert.Equal([graph.Path], model.Plan.SharedEffects);
            Assert.Equal("Filter", model.Rows.Single(row => row.Text == graph.Path).Icon);
            Click(window, "DeepCopy");
            await model.Ready;
            Assert.True(model.Deep);
            Assert.Equal(2, model.Plan!.CreatedFiles.Length);
            Assert.Contains(model.Plan.CreatedFiles, file => file.EndsWith(".nvgraph", StringComparison.Ordinal));
            Assert.Contains(model.Rows, row => row.Created && row.Icon == "Filter");
            Assert.Empty(model.Plan.SharedEffects);
            Assert.Equal(["Lake.png"], model.Plan.SharedMedia);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(window.IsVisible);
            Assert.Single(parent.Graphs);
            Assert.Equal(source.TimelineId, parent.Sequence.Tracks[0].Clips[0].CompositionId);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task<CompositionResourceWindow> Open(StudioController studio, Task task)
    {
        while (studio.Window.OwnedWindows.Count == 0 && !task.IsCompleted)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        if (task.IsFaulted)
        {
            await task;
        }
        var dialog = Assert.IsType<CompositionResourceWindow>(Assert.Single(studio.Window.OwnedWindows));
        await dialog.Model.Ready;
        return dialog;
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

    public void Dispose() => root.Delete(true);
}
