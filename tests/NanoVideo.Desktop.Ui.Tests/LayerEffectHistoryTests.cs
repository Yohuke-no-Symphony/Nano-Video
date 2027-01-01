using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Effects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class LayerEffectHistoryTests
{
    [AvaloniaFact]
    public Task ProjectMenuAndNodeToolbarOpenTheSameComposerAndOnlyConfirmationCreatesAFile() =>
        WithStudio(async studio =>
        {
            var window = studio.Window;
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var tree = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
            var graph = Assert.IsType<GraphEditorView>(panels[WorkbenchPanel.Graph]);
            window.ShowPanel(WorkbenchPanel.Assets);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var create = Assert.IsType<MenuFlyout>(tree.CreateButton.Flyout).Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, UiLanguage.Get("ProjectGraph"))).Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, UiLanguage.Get("LayerEffectCreate")));
            var before = studio.Document;
            create.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var canceled = Assert.Single(window.OwnedWindows.OfType<LayerEffectEditorWindow>());
            Assert.False(Assert.IsType<LayerEffectEditorViewModel>(canceled.DataContext).IsExtraction);
            canceled.Close(false);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, studio.Document);
            Assert.Null(studio.HistoryCheckpoint(null, true));
            window.ShowPanel(WorkbenchPanel.Graph);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Button Action(string name) => graph.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);
            Action("LayerEffectCreate").Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows.OfType<LayerEffectEditorWindow>());
            var model = Assert.IsType<LayerEffectEditorViewModel>(dialog.DataContext);
            Assert.False(model.IsExtraction);
            model.Name = "Passthrough";
            Assert.True(model.CanSave, model.Status);
            var id = model.Plan!.Asset.Id;
            dialog.Close(true);
            var users = Action("LayerEffectUsers");
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            wait.CancelAfter(TimeSpan.FromSeconds(10));
            // The document is committed before the composer resumes and opens the graph in the editor.
            while (studio.Document.Graphs.All(item => item.Id != id) || !users.IsEffectivelyEnabled)
            {
                await Task.Delay(10, wait.Token);
            }
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var asset = studio.Document.Graphs.Single(item => item.Id == id);
            Assert.Equal("Passthrough", asset.Name);
            Assert.True(File.Exists(Path.Combine(studio.File!.DirectoryPath, asset.Path)));
            Assert.Equal(before.Sequence, studio.Document.Sequence);
            Assert.NotNull(studio.HistoryCheckpoint(null, true));
            Assert.Equal(asset.Graph.Nodes.Select(node => node.Id), studio.CurrentGraph.Nodes.Select(node => node.Id));
            users.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var list = Assert.Single(window.OwnedWindows, owned => owned.Title == UiLanguage.Get("LayerEffectUsers"));
            var count = UiLanguage.Format("LayerEffectCount", asset.Name, 0);
            Assert.Contains(list.GetVisualDescendants().OfType<TextBlock>(), item => item.Text == count);
            list.Close();
        });

    [AvaloniaFact]
    public Task AnExternalPropertyInputListsOnlyMatchingChannelsAndCannotReadItself() =>
        WithStudio(async studio =>
        {
            var document = studio.Document;
            var track = document.Sequence.Tracks[0];
            var peer = new Clip(Guid.NewGuid(), "Other layer", ClipKind.Shape, 2, 2)
            {
                Shape = new(), Transform = new() { Opacity = .75 }
            };
            var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Multiply)
            {
                Source = new(peer.Id, "Opacity")
            };
            var source = track.Clips[0] with { Drivers = new() { ["Opacity"] = [driver] } };
            var loop = peer with
            {
                Id = Guid.NewGuid(), Name = "Loop", Start = 4,
                Drivers = new()
                {
                    ["Opacity"] = [driver with { Id = Guid.NewGuid(), Source = new(source.Id, "Opacity") }]
                }
            };
            studio.Edit(document with
            {
                Sequence = document.Sequence with { Tracks = [track with { Clips = [source, peer, loop] }] }
            });
            var plan = Plan(studio.Document, source);
            await studio.ApplyLayerEffectAsync(plan, true);
            var window = studio.Window;
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            editor.Select(new(track.Id, source.Id, plan.Instance.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var inspector = Assert.IsType<ScrollViewer>(panels[WorkbenchPanel.Properties]);
            var picker = inspector.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "LayerEffectSource");
            Assert.Collection(picker.Items, value => Assert.Contains(peer.Name, Assert.IsType<string>(value)),
                value => Assert.Contains(loop.Name, Assert.IsType<string>(value)));
            Assert.Equal(0, picker.SelectedIndex);
            var before = studio.Document;
            var revision = studio.Revision;
            picker.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(before, studio.Document);
            Assert.Equal(revision, studio.Revision);
            Assert.Equal(0, picker.SelectedIndex);
            var runtime = LayerEffectRuntime.Expand(studio.Document);
            Assert.Equal(.75, new PropertyFrame(runtime.Sequence, 0).Transform(source.Id).Opacity, 6);
        });

    [AvaloniaFact]
    public Task ReopeningTheSameFileDuringCompositionRejectsTheOldDialog() =>
        WithStudio(async studio =>
        {
            var window = studio.Window;
            var file = studio.File!;
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var graph = Assert.IsType<GraphEditorView>(panels[WorkbenchPanel.Graph]);
            window.ShowPanel(WorkbenchPanel.Graph);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            graph.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "LayerEffectCreate")
                .Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows.OfType<LayerEffectEditorWindow>());
            var model = Assert.IsType<LayerEffectEditorViewModel>(dialog.DataContext);
            model.Name = "Stale";
            studio.Attach(file);
            dialog.Close(true);
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            wait.CancelAfter(TimeSpan.FromSeconds(10));
            while (window.OwnedWindows.All(owned => owned.Title != UiLanguage.Get("ActionFailed")))
            {
                await Task.Delay(10, wait.Token);
            }
            var warning = Assert.Single(window.OwnedWindows, owned => owned.Title == UiLanguage.Get("ActionFailed"));
            warning.Close();
            Assert.Equal(file.Document, studio.Document);
            Assert.Null(studio.HistoryCheckpoint(null, true));
            Assert.False(File.Exists(Path.Combine(file.DirectoryPath, "Assets", "Stale.nvgraph")));
        });

    [AvaloniaFact]
    public Task ANewInstanceBlocksProjectUndoUntilItsOwnTimelineIsUndoneAndSurvivesBothRedos() =>
        WithStudio(async studio =>
        {
            var file = studio.File!;
            var original = studio.Document;
            var first = original.TimelineId;
            var second = original.Timelines.Single(item => item.Id != first).Id;
            var source = original.Sequence.Tracks[0].Clips[0];
            var plan = Plan(original, source);
            await studio.ApplyLayerEffectAsync(plan, true);
            var path = Path.Combine(file.DirectoryPath, "Assets", "Extracted.nvgraph");
            var meta = path + ".meta";
            Assert.True(File.Exists(path));
            var identity = File.ReadAllText(meta);
            var revision = studio.HistoryCheckpoint(null, true)!.Id;
            Assert.Equal(plan.Instance.Id, Assert.Single(ProjectReferences.Effects(studio.Document.Sequence)).Id);
            Assert.True(await studio.SwitchTimelineAsync(second));
            var track = studio.Document.Sequence.Tracks[0];
            var target = track.Clips[0];
            studio.Edit(studio.Document with { Sequence = TimelineProperties.ChangeClip(studio.Document.Sequence,
                target.Id, clip => clip with { Name = "Keep this unrelated edit" }) });
            var timeline = Assert.IsType<TimelinePanel>(studio.Window.Workbench.Tools
                .Single(item => item.Panel == WorkbenchPanel.Timeline).Body.Content);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var graph = studio.Document.Graphs.Single(item => item.Id == plan.Asset.Id);
            editor.PlaceGraph(graph, track.Id, 0, new(null, graph.Id, [], ClipId: target.Id));
            var other = Assert.Single(ProjectReferences.Effects(studio.Document.Sequence));
            Assert.NotEqual(plan.Instance.Id, other.Id);
            Assert.Equal(plan.Asset.Id, other.GraphId);
            var step = studio.HistoryCheckpoint(second, true)!.Id;
            await Assert.ThrowsAsync<InvalidDataException>(() => studio.RestoreProjectEditAsync(true, revision));
            Assert.Equal(revision, studio.HistoryCheckpoint(null, true)!.Id);
            Assert.Equal(step, studio.HistoryCheckpoint(second, true)!.Id);
            Assert.Equal(identity, File.ReadAllText(meta));
            studio.RestoreTimelineEdit(second, true, step);
            Assert.Empty(ProjectReferences.Effects(studio.Document.Sequence));
            await studio.RestoreProjectEditAsync(true, revision);
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(meta));
            Assert.DoesNotContain(studio.Document.Graphs, item => item.Id == graph.Id);
            Assert.Null(studio.HistoryCheckpoint(second, false));
            Assert.Throws<InvalidOperationException>(() => studio.RestoreTimelineEdit(second, false, step));
            Assert.Equal("Keep this unrelated edit", studio.Document.Sequence.Tracks[0].Clips[0].Name);
            var restored = TimelineFiles.Select(studio.Document, first);
            Assert.Empty(ProjectReferences.Effects(restored.Sequence));
            Assert.Equal(source.Drivers["Opacity"][0].Id, restored.Sequence.Tracks[0].Clips[0].Drivers["Opacity"][0].Id);
            await studio.RestoreProjectEditAsync(false, revision);
            Assert.Equal(identity, File.ReadAllText(meta));
            Assert.Equal(step, studio.HistoryCheckpoint(second, false)!.Id);
            studio.RestoreTimelineEdit(second, false, step);
            Assert.Equal(other.Id, Assert.Single(ProjectReferences.Effects(studio.Document.Sequence)).Id);
            Assert.Equal("Keep this unrelated edit", studio.Document.Sequence.Tracks[0].Clips[0].Name);
            var linked = TimelineFiles.Select(studio.Document, first);
            Assert.Equal(plan.Instance.Id, Assert.Single(ProjectReferences.Effects(linked.Sequence)).Id);
        });

    [AvaloniaFact]
    public Task SaveOnlyWithAnUnrelatedDraftIsOneInMemoryOperationAndNeverWritesTheDraft() =>
        WithStudio(async studio =>
        {
            var original = studio.Document;
            var file = studio.File!;
            studio.Edit(original with { Width = 480 });
            var before = studio.Document;
            var plan = Plan(before, before.Sequence.Tracks[0].Clips[0]);
            await studio.ApplyLayerEffectAsync(plan, false);
            var created = studio.Document.Graphs.Single(item => item.Id == plan.Asset.Id);
            var path = Path.Combine(file.DirectoryPath, created.Path);
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(path + ".meta"));
            Assert.Equal(original.Width, ProjectStore.Open(file.Path).Document.Width);
            Assert.Equal(480, studio.Document.Width);
            Assert.Equal(before.Sequence, studio.Document.Sequence);
            var checkpoint = studio.HistoryCheckpoint(null, true)!.Id;
            await studio.RestoreProjectEditAsync(true, checkpoint);
            Assert.Equal(480, studio.Document.Width);
            Assert.DoesNotContain(studio.Document.Graphs, item => item.Id == plan.Asset.Id);
            await studio.RestoreProjectEditAsync(false, checkpoint);
            Assert.Contains(studio.Document.Graphs, item => item.Id == plan.Asset.Id);
            Assert.False(File.Exists(path));
            Assert.Equal(original.Width, ProjectStore.Open(file.Path).Document.Width);
        });

    [AvaloniaFact]
    public Task DeferredAssociationTracksTheFirstExplicitSaveAcrossTimelineSwitchesAndRepeatedRestores() =>
        WithStudio(async studio =>
        {
            var project = studio.Document;
            var second = project.Timelines.Single(item => item.Id != project.TimelineId);
            studio.Edit(project with { Width = 432 });
            var plan = Plan(studio.Document, studio.Document.Sequence.Tracks[0].Clips[0]);
            await studio.ApplyLayerEffectAsync(plan, true);
            var checkpoint = studio.HistoryCheckpoint(null, true)!.Id;
            var path = Path.Combine(studio.File!.DirectoryPath, "Assets", "Extracted.nvgraph");
            var meta = path + ".meta";
            Assert.False(File.Exists(path));
            Assert.Equal(project.Width, ProjectStore.Open(studio.File.Path).Document.Width);
            Assert.True(await studio.SwitchTimelineAsync(second.Id));
            await studio.SaveProjectAsync();
            var identity = File.ReadAllBytes(meta);
            var contents = File.ReadAllBytes(path);
            for (var i = 0; i < 2; i++)
            {
                await studio.RestoreProjectEditAsync(true, checkpoint);
                Assert.False(File.Exists(path));
                Assert.False(File.Exists(meta));
                Assert.Equal(second.Id, studio.Document.TimelineId);
                Assert.Equal(432, TimelineFiles.Select(studio.Document, project.TimelineId).Width);
                Assert.DoesNotContain(ProjectStore.Open(studio.File.Path).Document.Graphs, graph => graph.Id == plan.Asset.Id);
                await studio.RestoreProjectEditAsync(false, checkpoint);
                Assert.Equal(contents, File.ReadAllBytes(path));
                Assert.Equal(identity, File.ReadAllBytes(meta));
                Assert.Equal(plan.Instance.Id, Assert.Single(ProjectReferences.Effects(
                    TimelineFiles.Select(studio.Document, project.TimelineId).Sequence)).Id);
            }
            var other = ProjectCreationService.Create(studio.File.DirectoryPath, ProjectDocument.CreateDefault("Another scene"));
            studio.Attach(other);
            await studio.SaveProjectAsync();
            Assert.Null(studio.HistoryCheckpoint(null, true));
            Assert.Equal(contents, File.ReadAllBytes(path));
            Assert.Equal(identity, File.ReadAllBytes(meta));
        });

    [AvaloniaFact]
    public Task ConcurrentExternalCreationIsNotOverwrittenOrPartlyAssociated() =>
        WithStudio(async studio =>
        {
            var file = studio.File!;
            var before = studio.Document;
            var plan = Plan(before, before.Sequence.Tracks[0].Clips[0]);
            var path = Path.Combine(file.DirectoryPath, "Assets", "Extracted.nvgraph");
            var external = System.Text.Json.JsonSerializer.Serialize(EffectGraphs.Create(GraphKind.Filter, "External"));
            File.WriteAllText(path, external);
            var checkpoint = studio.HistoryCheckpoint(null, true);
            await Assert.ThrowsAsync<IOException>(() => studio.ApplyLayerEffectAsync(plan, true));
            Assert.Equal(checkpoint, studio.HistoryCheckpoint(null, true));
            Assert.Equal(before, studio.Document);
            Assert.False(File.Exists(path + ".meta"));
            Assert.Equal(external, File.ReadAllText(path));
        });

    private static LayerEffectPlan Plan(ProjectDocument source, Clip clip) => LayerEffectBuilder.Extract(source,
        clip.Id, EffectGraphs.Create(GraphKind.Filter, "Extracted"), LayerEffectSelection.From(clip));

    private static async Task WithStudio(Func<StudioController, Task> check)
    {
        var root = Directory.CreateTempSubdirectory("nv-layer-history-");
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var clip = new Clip(Guid.NewGuid(), "Source", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Drivers = new() { ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = new(.5) }] }
        };
        var target = new Clip(Guid.NewGuid(), "Target", ClipKind.Shape, 0, 2) { Shape = new() };
        var original = new ProjectDocument("Scene", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectCreationService.Create(root.FullName, original);
        var extra = TimelineFiles.Create(file.Document, "Other") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "B", TrackKind.Standard) { Clips = [target] }] }
        };
        ProjectStore.Save(file with { Document = TimelineFiles.Select(extra, file.Document.TimelineId) });
        file = ProjectStore.Open(file.Path);
        try
        {
            studio.Attach(file);
            window.Show();
            await check(studio);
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
            root.Delete(true);
        }
    }
}
