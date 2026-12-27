using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Assets;
using VisualMusic.Desktop.NodeEditor;
using VisualMusic.Desktop.Studio;
using VisualMusic.Desktop.Timeline;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class TimelineWorkspaceTests
{
    [AvaloniaFact]
    public async Task TimelineTabsAndAssetTreeSwitchViewsWithoutDiscardingOtherEdits()
    {
        var root = Directory.CreateTempSubdirectory("vm-tabs-");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原曲") with
        {
            Graph = NodeCatalog.Default()
        });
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
            var button = tracks.Tabs.GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(ToolTip.GetTip(b), "节选.vmtimeline"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
            Assert.True(File.Exists(Path.Combine(file.DirectoryPath, "Assets/Timelines/短片.vmtimeline")));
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
            var directory = Path.Combine(file.DirectoryPath, "Assets/Visual");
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
        if (Environment.GetEnvironmentVariable("VISUAL_MUSIC_TIMELINE_CAPTURE_SAMPLE") is not { } path)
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
            studio.EnterSubgraph(file.Document.Graph!.Nodes.Single(n => n.Label == "日蚀背景").Id);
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
