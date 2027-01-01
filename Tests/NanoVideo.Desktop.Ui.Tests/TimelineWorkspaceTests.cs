using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineWorkspaceTests
{
    [AvaloniaFact]
    public void PreviewRefreshesPlaybackActionsAndHintsWithoutTranslatingRawMessages()
    {
        var original = UiLanguage.Current;
        var model = new PlaybackViewModel { CanPlay = true };
        var preview = new PreviewPanel(model, new SkiaFrameView());
        var window = new Window { Width = 720, Height = 400, Content = preview };
        try
        {
            window.Show();
            UiLanguage.Use("en-US");
            using var frame = window.CaptureRenderedFrame();
            var play = preview.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PreviewPlay");
            var labels = preview.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var hint = labels.Single(label => label.Text == "Waiting for preview");
            var scale = labels.Single(label => label.Name == "PreviewScale");
            Assert.Equal("Play", ToolTip.GetTip(play));
            Assert.Equal("Play", AutomationProperties.GetName(play));
            Assert.Equal("Fit", scale.Text);

            model.Playing = true;
            model.SetPreviewHint("PreparingFrame");
            UiLanguage.Use("ja-JP");
            Assert.Equal(UiLanguage.Get("Pause"), ToolTip.GetTip(play));
            Assert.Equal(UiLanguage.Get("Pause"), AutomationProperties.GetName(play));
            Assert.Equal(UiLanguage.Get("SequenceFit"), scale.Text);
            Assert.Equal(UiLanguage.Get("PreparingFrame"), hint.Text);
            Assert.False(hint.IsHitTestVisible);

            model.Playing = false;
            model.EmptyPreview = "保存";
            UiLanguage.Use("en-US");
            Assert.Equal("Play", ToolTip.GetTip(play));
            Assert.Equal("保存", hint.Text);
            Assert.True(hint.IsHitTestVisible);
            Assert.Equal("保存", ToolTip.GetTip(hint));
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void TimelineLocalizesControlHintsButKeepsTrackNamesVerbatim()
    {
        var original = UiLanguage.Current;
        var model = new PlaybackViewModel();
        var track = new Track(Guid.NewGuid(), "播放", TrackKind.Standard);
        model.Editor.Show(ProjectDocument.CreateDefault("时间线") with { Sequence = new() { Tracks = [track] } });
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 840, Height = 300, Content = panel };
        try
        {
            window.Show();
            UiLanguage.Use("en-US");
            using var frame = window.CaptureRenderedFrame();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var split = panel.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "TimelineSplit");
            Assert.Equal("Split clip", ToolTip.GetTip(split));
            window.MouseMove(board.TranslatePoint(new Point(60, 20), window)!.Value);
            Assert.Equal(track.Name, ToolTip.GetTip(board));
            UiLanguage.Use("ja-JP");
            Assert.Equal(UiLanguage.Get("SequenceSplit"), ToolTip.GetTip(split));
            window.MouseMove(board.TranslatePoint(new Point(65, 20), window)!.Value);
            Assert.Equal(track.Name, ToolTip.GetTip(board));
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void DoubleClickingGeneratorKeepsClipSelectionAndInspector(bool previouslyOpened, bool multiSelect)
    {
        var root = Directory.CreateTempSubdirectory("nv-clip-graph-");
        var other = Subgraphs.Create("子图");
        var title = new Clip(Guid.NewGuid(), "片名", ClipKind.Text, 0, 5) { Text = new("标题") };
        var titles = new Track(Guid.NewGuid(), "文字", TrackKind.Standard) { Clips = [title] };
        var document = GeneratorFixture.Attach(new("片段选择", 320, 180, new(24))
        {
            Graphs = [other],
            Sequence = new() { Tracks = [titles] }
        }, NodeCatalog.Default());
        var file = ProjectCreationService.Create(root.FullName, document);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var graph = Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]);
            var properties = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var track = editor.Sequence.Tracks[0];
            var clip = Assert.Single(track.Clips);
            var generator = clip.Generator!;
            var node = editor.Graph(generator.GraphId)!.Graph.Nodes.First();
            if (previouslyOpened)
            {
                studio.OpenGraphFile(generator.GraphId);
                graph.SelectNode(node.Id);
                studio.OpenGraphFile(other.Id);
            }
            if (multiSelect)
            {
                editor.Select(new(track.Id, clip.Id));
                editor.Select(new(titles.Id, title.Id), extend: true);
            }
            using var frame = window.CaptureRenderedFrame();
            var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var x = TimelineBoard.HEADER + editor.Range.Pixel(clip.Duration / 2, board.Bounds.Width - TimelineBoard.HEADER);
            var center = board.TranslatePoint(new(x, editor.Rows[0].Height / 2), window)!.Value;
            for (var click = 0; click < 2; click++)
            {
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
            }
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(studio.CurrentGraph.Nodes, item => item.Id == node.Id);
            Assert.Equal(new TimelineSelection(track.Id, clip.Id), editor.Selection);
            Assert.Equal(clip.Id, Assert.Single(editor.SelectedClips));
            Assert.Empty(graph.SelectedIds);
            Assert.Contains(properties.GetLogicalDescendants().OfType<TextBox>(), box => box.Text == clip.Name);

            graph.SelectNode(node.Id);
            Assert.Equal(clip.Id, editor.Selection.ClipId);
            Assert.Contains(properties.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, UiLanguage.Get("Properties")));
            graph.ClearSelection();
            Assert.Contains(properties.GetLogicalDescendants().OfType<TextBox>(), box => box.Text == clip.Name);
            studio.OpenGraphFile(other.Id);
            Assert.Equal(default, editor.Selection);
            Assert.Empty(editor.SelectedClips);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void InspectorEditsOnlyTheSelectedTitleAndUndoSurvivesOpeningTheChild()
    {
        var root = Directory.CreateTempSubdirectory("nv-title-");
        var title = new Clip(Guid.NewGuid(), "字段", ClipKind.Text, 0, 2)
        {
            FieldName = "标题", Text = new("原始标题")
        };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("片头", 320, 180, new(24))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "文字", TrackKind.Standard) { Clips = [title] }] }
        });
        var child = file.Document.TimelineId;
        var a = new Clip(Guid.NewGuid(), "甲", ClipKind.Composition, 0, 2) { CompositionId = child };
        var b = a with { Id = Guid.NewGuid(), Start = 2 };
        var track = new Track(Guid.NewGuid(), "节目", TrackKind.Standard) { Clips = [a, b] };
        var parent = TimelineFiles.Create(file.Document, "主合成") with { Sequence = new() { Tracks = [track] } };
        var project = ProjectStore.Persist(file with { Document = parent });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var properties = Assert.IsType<StackPanel>(Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]).Content);
            editor.Select(new(track.Id, b.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var input = properties.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Text == "原始标题");
            input.Text = "新标题";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            var clips = studio.Document.Sequence.Tracks[0].Clips;
            Assert.Empty(clips[0].TextOverrides);
            Assert.Equal("新标题", clips[1].TextOverrides[title.Id]);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var trigger = properties.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorMenu");
            Assert.True(trigger.IsEffectivelyVisible && trigger.IsEffectivelyEnabled);
            var menu = Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>().ToArray();
            foreach (var key in new[] { "CompositionOpen", "CompositionDetach", "CompositionReset" })
            {
                Assert.DoesNotContain(properties.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, UiLanguage.Get(key)));
                Assert.True(Assert.Single(menu, item => item.Name == key).IsEnabled);
            }
            menu.Single(item => item.Name == "CompositionOpen").Command!.Execute(null);
            Assert.Equal(child, studio.Document.TimelineId);
            Assert.Equal("原始标题", studio.Document.Sequence.Tracks[0].Clips[0].Text!.Content);
            window.Commands.Single(c => c.Id == "ParentComposition").Command.Execute(null);
            Assert.Equal(parent.TimelineId, studio.Document.TimelineId);
            window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Assert.All(studio.Document.Sequence.Tracks[0].Clips, clip => Assert.Empty(clip.TextOverrides));
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task AssetTreeSwitchesViewsWithoutDiscardingOtherEdits()
    {
        var root = Directory.CreateTempSubdirectory("vm-tabs-");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原曲"));
        var first = file.Document.TimelineId;
        var second = TimelineFiles.Create(file.Document, "节选", first) with { Range = new(30, 45, true) };
        var both = ProjectStore.Persist(file with { Document = TimelineFiles.Select(second, first) });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(both);
            window.Show();
            var panels = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var assets = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
            var tracks = Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline]);
            using var capture = window.CaptureRenderedFrame();
            var tree = assets.Model;
            var preview = window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview);
            Assert.Equal(UiLanguage.Get("Panel.Preview"), preview.Title);
            Assert.Equal(2, tree.Visible.Count(r => r.Timeline));
            studio.Edit(studio.Document with { Width = 640 });
            Assert.DoesNotContain(tracks.GetVisualDescendants(), view => view.Name == "TimelineTabs");
            tree.Activate(tree.Visible.Single(r => r.Id == second.TimelineId));
            Assert.Equal(second.TimelineId, studio.Document.TimelineId);
            Assert.Equal(30, studio.Document.Range.Start);
            Assert.Equal("节选 - 原曲 * - NanoVideo", window.Title);
            Assert.Equal(UiLanguage.Get("Panel.Preview"), preview.Title);
            studio.Edit(studio.Document with { Height = 900 });
            tree.Activate(tree.Visible.Single(r => r.Id == first));
            Assert.Equal(640, studio.Document.Width);
            Assert.Equal(0, studio.Document.Range.Start);
            window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Assert.Equal(1920, studio.Document.Width);
            await studio.SwitchTimelineAsync(second.TimelineId);
            Assert.Equal(900, studio.Document.Height);
            var current = tree.Visible.Single(r => r.Id == second.TimelineId);
            tree.Rename(current, "短片");
            Assert.True(File.Exists(Path.Combine(file.DirectoryPath, "Assets/短片.nvtimeline")));
            Assert.Equal("短片", studio.Document.TimelineName);
            Assert.Equal("短片 - 原曲 * - NanoVideo", window.Title);
            Assert.Equal(UiLanguage.Get("Panel.Preview"), preview.Title);
        }
        finally
        {
            studio.Attach(both);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task SavedGraphAndTimelineRevisionsSurviveFurtherTimelineEditsAndRefresh()
    {
        var root = Directory.CreateTempSubdirectory("nv-save-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var graph = new GraphAsset(Guid.NewGuid(), "频谱", new([], [])) { Kind = GraphKind.Generator };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("连续编辑") with
        {
            Graphs = [graph]
        });
        try
        {
            studio.Attach(file);
            window.Show();
            var panel = window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Timeline);
            var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(panel.Body.Content).DataContext).Editor;
            var save = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Save").Command);
            var changed = Assert.Single(studio.Document.Graphs) with { Category = "新分类" };
            studio.Edit(studio.Document with { Graphs = [changed] });
            await Save();
            Assert.Same(studio.Document, editor.Document);
            var marker = new TimelineMarker(Guid.NewGuid(), "片头", 1, MarkerKind.Chapter);
            editor.Commit(sequence => sequence with { Markers = [marker] });
            Assert.Equal(Assert.Single(ProjectStore.Open(file.Path).Document.GraphFiles).Revision,
                Assert.Single(studio.Document.GraphFiles).Revision);
            await studio.RefreshAssetsAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(marker, Assert.Single(studio.Document.Sequence.Markers));
            await Save();
            editor.Commit(sequence => sequence with { Markers = [marker with { Start = 2 }] });
            Assert.Equal(Assert.Single(ProjectStore.Open(file.Path).Document.TimelineFiles).Revision,
                Assert.Single(studio.Document.TimelineFiles).Revision);
            await Save();
            var reopened = ProjectStore.Open(file.Path).Document;
            Assert.Equal("新分类", Assert.Single(reopened.Graphs).Category);
            Assert.Equal(2, Assert.Single(reopened.Sequence.Markers).Start);
            Assert.Empty(window.OwnedWindows);

            Task Save() => save.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task RefreshDetectsGraphChangesWithUnchangedFileMetadataAndBacksUpLocalEdits()
    {
        var root = Directory.CreateTempSubdirectory("nv-conflict-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var graph = new GraphAsset(Guid.NewGuid(), "频谱", new([], [])) { Kind = GraphKind.Generator, Category = "a" };
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("外部修改") with
        {
            Graphs = [graph]
        });
        try
        {
            studio.Attach(file);
            window.Show();
            studio.Edit(studio.Document with { Width = 960 });
            var original = Assert.Single(file.Document.Graphs);
            var path = Path.Combine(file.DirectoryPath, original.Path);
            var stamp = File.GetLastWriteTimeUtc(path);
            var length = new FileInfo(path).Length;
            JsonFile.Write(path, original with { Category = "b" });
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.Equal(length, new FileInfo(path).Length);
            Assert.Throws<IOException>(() => ProjectStore.Persist(studio.File!));

            await Refresh(2);
            Assert.Equal(960, studio.Document.Width);
            Assert.Equal("a", Assert.Single(studio.Document.Graphs).Category);
            Assert.Equal("b", JsonFile.Read<GraphAsset>(path).Category);
            await Refresh(1);
            var backup = Assert.Single(Directory.GetFiles(Path.Combine(file.DirectoryPath, "backup"), "*.nvproj"));
            Assert.Equal(960, ProjectStore.Restore(studio.File!, backup).Document.Width);
            Assert.Equal("b", Assert.Single(studio.Document.Graphs).Category);
            Assert.Equal("b", Assert.Single(ProjectStore.Persist(studio.File!).Document.Graphs).Category);

            async Task Refresh(int choice)
            {
                var task = studio.RefreshAssetsAsync();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                while (!task.IsCompleted && !window.OwnedWindows.Any())
                {
                    await Task.Delay(10, timeout.Token);
                }
                Assert.Single(window.OwnedWindows).Close(choice);
                await task.WaitAsync(timeout.Token);
            }
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task AssetRefreshFollowsPreferenceAndRetainsMovedFiles()
    {
        var root = Directory.CreateTempSubdirectory("vm-assets-");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("素材刷新"));
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        try
        {
            studio.Attach(file);
            window.Show();
            var directory = Path.Combine(file.DirectoryPath, "Assets");
            var path = Path.Combine(directory, "外部图片.png");
            File.WriteAllBytes(path, [0]);
            await studio.InspectAssetsAsync();
            await studio.InspectAssetsAsync();
            Assert.Empty(studio.Document.Assets);
            await studio.RefreshAssetsAsync();
            var id = Assert.Single(studio.Document.Assets).Id;
            host.Configure(host.Settings with { AutoRefreshAssets = true });
            var renamed = Path.Combine(directory, "重命名.png");
            File.Move(path, renamed);
            await studio.InspectAssetsAsync();
            await studio.InspectAssetsAsync();
            var item = Assert.Single(studio.Document.Assets);
            Assert.Equal(id, item.Id);
            Assert.Equal("重命名.png", item.Name);
            var view = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
            var tree = view.Model;
            tree.CreateFolder(AssetFolders.Root, "场景");
            tree.Move(tree.Visible.Single(r => r.Id == id), studio.Document.Folders.Single().Id);
            tree.Rename(tree.Visible.Single(r => r.Id == id), "天空");
            Assert.True(File.Exists(Path.Combine(directory, "场景/天空.png")));
            Assert.False(File.Exists(renamed));
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task InspectLocalMultiTimelineSample()
    {
        if (Environment.GetEnvironmentVariable("NANOVIDEO_TIMELINE_CAPTURE_SAMPLE") is not { } path)
        {
            return;
        }
        var file = ProjectStore.Open(path);
        var root = Directory.CreateTempSubdirectory("vm-review-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(file);
            window.Width = 1560;
            window.Height = 1000;
            window.Show();
            var panels = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var tracks = Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline]);
            var transport = Assert.IsType<PlaybackViewModel>(tracks.DataContext);
            var editor = Assert.IsType<GraphEditorView>(panels[WorkbenchPanel.Graph]);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!transport.CanPlay)
            {
                await Task.Delay(30, limit.Token);
            }
            transport.Seek(2.4);
            studio.OpenGraphFile(file.Document.Graphs.First().Id);
            editor.Canvas.Fit();
            await Task.Delay(180, limit.Token);
            var treeButton = editor.Navigator.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "GraphTreeButton");
            treeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var capture = window.CaptureRenderedFrame();
            Assert.NotNull(capture);
            capture.Save(Path.Combine(file.DirectoryPath, "..", "multi-timeline.png"),
                Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }
}
