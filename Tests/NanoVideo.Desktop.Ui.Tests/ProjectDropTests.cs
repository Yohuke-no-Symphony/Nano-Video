using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectDropTests
{
    [AvaloniaFact]
    public async Task MaterialAndNodeScriptsUseTheTransformedGraphPositionAndRespectReadOnlyGraphs()
    {
        var root = Directory.CreateTempSubdirectory("nv-graph-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        try
        {
            var graph = new GraphAsset(Guid.NewGuid(), "Gradient", new([], [])) { Kind = GraphKind.Generator };
            var code = NodeCatalog.Create("Code", 0, 0);
            var shader = NodeCatalog.Create("Shader", 0, 0);
            var material = new MaterialAsset(Guid.NewGuid(), shader.Id);
            var component = Component();
            var project = new ProjectDocument("Drop", 320, 180, new(60))
            {
                Graphs = [graph],
                Scripts =
                [
                    new(code.Id, "Code", "Curve", ScriptLanguage.CreateClass("Code", "Curve", code.Id), code.Ports)
                    {
                        Path = "Assets/Effects/Curve.cs"
                    },
                    new(shader.Id, "Shader", "Tint", shader.Source, shader.Ports) { Path = "Assets/Effects/Tint.hlsl" },
                    component
                ],
                Resources = [new(material.Id, "Assets/Looks/Tint.nvmat", JsonSerializer.Serialize(material))]
            };
            var file = ProjectCreationService.Create(root.FullName, project);
            studio.Attach(ProjectStore.Open(file.Path));
            window.Show();
            studio.OpenGraphFile(graph.Id);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var canvas = Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]).Canvas;
            canvas.ZoomAt(new(125, 75), .75);
            NodeGraph Graph() => studio.Document.Graphs.Single(item => item.Id == graph.Id).Graph;
            AssetTreeRow Row(Guid id) => Assert.IsType<AssetTreeRow>(assets.Model.Find(id));
            var stale = Row(code.Id);
            Assert.Equal(DragDropEffects.None, Drop(canvas, Row(component.Id), new(20, 30)));
            Assert.Empty(Graph().Nodes);
            var target = new Point(70, 45);
            var location = canvas.ToScreen(target);
            Assert.Equal(DragDropEffects.Copy, Drop(canvas, Row(material.Id), location, preview: true));
            Assert.Empty(Graph().Nodes);
            Assert.Equal(DragDropEffects.Copy, Drop(canvas, Row(material.Id), location));
            var load = Assert.Single(Graph().Nodes, item => item.Kind == "LoadMaterial");
            var apply = Assert.Single(Graph().Nodes, item => item.Kind == "ApplyMaterial");
            Assert.Equal(material.Id, load.MaterialId);
            Assert.Equal(target.X, load.X, 5);
            Assert.Equal(target.Y, load.Y, 5);
            Assert.Equal(new Connection(load.Id, "material", apply.Id, "material"), Assert.Single(Graph().Connections));
            Assert.Equal(DragDropEffects.None, Drop(canvas, stale, location));
            foreach (var node in new[] { shader, code })
            {
                var point = new Point(node == code ? 110 : 35, 165);
                Assert.Equal(DragDropEffects.Copy, Drop(canvas, Row(node.Id), canvas.ToScreen(point)));
                var placed = Assert.Single(Graph().Nodes, item => item.ScriptId == node.Id);
                Assert.Equal(point.X, placed.X, 5);
                Assert.Equal(point.Y, placed.Y, 5);
                Assert.NotEqual(placed.Id, node.Id);
            }
            var original = Graph();
            studio.OpenGraphFile(TransitionPresets.All.First().Id);
            Assert.Equal(DragDropEffects.None, Drop(canvas, Row(material.Id), location));
            Assert.Equal(DragDropEffects.None, Drop(canvas, Row(code.Id), location));
            Assert.Equal(original, Graph());
            studio.Attach(file);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ComponentTargetsTheExactClipTrackOrGroupAndRejectsLockedOwners()
    {
        var root = Directory.CreateTempSubdirectory("nv-component-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        try
        {
            var component = Component();
            var clip = new Clip(Guid.NewGuid(), "Logo", ClipKind.Shape, 0, 2) { Shape = new() };
            var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group);
            var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { ParentId = group.Id, Clips = [clip] };
            var locked = new Track(Guid.NewGuid(), "Locked", TrackKind.Standard) { Locked = true };
            var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Components", 320, 180, new(60))
            {
                Scripts = [component], Sequence = new() { Tracks = [group, track, locked] }
            });
            studio.Attach(file);
            window.Show();
            window.ShowPanel(WorkbenchPanel.Timeline);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
            Track Read(Track owner) => studio.Document.Sequence.Tracks.Single(item => item.Id == owner.Id);
            DragDropEffects Attach(Track owner, bool onClip = false, bool preview = false)
            {
                var row = editor.Rows.Single(r => r.IsTrack && r.Track.Id == owner.Id);
                var point = new Point(onClip ? TimelineBoard.HEADER + 3 : 32, row.Top + 7 - board.Offset);
                return Drop(board, Assert.IsType<AssetTreeRow>(assets.Model.Find(component.Id)), point, preview);
            }
            Assert.Equal(DragDropEffects.None, Attach(locked));
            Assert.Empty(Read(locked).Components);
            Assert.Equal(DragDropEffects.Copy, Attach(track, true, true));
            Assert.Empty(Read(track).Clips.Single().Components);
            Assert.Equal(DragDropEffects.Copy, Attach(track, true));
            Assert.Equal(clip.Id, editor.Selection.ClipId);
            Assert.Equal(component.Id, Assert.Single(Read(track).Clips.Single().Components).ScriptId);
            Assert.Empty(Read(track).Components);
            Assert.Equal(DragDropEffects.Copy, Attach(track));
            Assert.Null(editor.Selection.ClipId);
            Assert.Equal(component.Id, Assert.Single(Read(track).Components).ScriptId);
            Assert.Equal(DragDropEffects.Copy, Attach(group));
            Assert.Equal(group.Id, editor.Selection.TrackId);
            Assert.Equal(component.Id, Assert.Single(Read(group).Components).ScriptId);
            Assert.Single(Read(track).Clips.Single().Components);
            Assert.Equal(0, editor.Now);
            studio.Attach(file);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    private static ScriptAsset Component()
    {
        var id = Guid.NewGuid();
        return new(id, "Code", "Pulse", ScriptLanguage.CreateClass("Component", "Pulse", id), [])
        {
            Path = "Assets/Tools/Pulse.cs"
        };
    }

    private static DragDropEffects Drop(Control target, AssetTreeRow row, Point point, bool preview = false)
    {
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
        DragEventArgs args = new(preview ? DragDrop.DragOverEvent : DragDrop.DropEvent,
            data, target, point, KeyModifiers.None);
        target.RaiseEvent(args);
        Assert.True(args.Handled);
        return args.DragEffects;
    }
}
