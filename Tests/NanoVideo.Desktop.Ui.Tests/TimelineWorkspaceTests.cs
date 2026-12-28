using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineWorkspaceTests
{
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
            var input = properties.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Text == "原始标题");
            input.Text = "新标题";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            var clips = studio.Document.Sequence.Tracks[0].Clips;
            Assert.Empty(clips[0].TextOverrides);
            Assert.Equal("新标题", clips[1].TextOverrides[title.Id]);
            var enter = properties.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, UiLanguage.Get("CompositionOpen")));
            enter.Command!.Execute(null);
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
            Assert.Equal(2, tree.Visible.Count(r => r.Timeline));
            studio.Edit(studio.Document with { Width = 640 });
            Assert.DoesNotContain(tracks.GetVisualDescendants(), view => view.Name == "TimelineTabs");
            tree.Activate(tree.Visible.Single(r => r.Id == second.TimelineId));
            Assert.Equal(second.TimelineId, studio.Document.TimelineId);
            Assert.Equal(30, studio.Document.Range.Start);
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
            Assert.True(File.Exists(Path.Combine(file.DirectoryPath, "Assets/Timelines/短片.nvtimeline")));
            Assert.Equal("短片", studio.Document.TimelineName);
        }
        finally
        {
            studio.Attach(both);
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
            var directory = Path.Combine(file.DirectoryPath, "Assets/Media/Images");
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
            tree.CreateFolder(AssetFolders.VisualRoot, "场景");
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
