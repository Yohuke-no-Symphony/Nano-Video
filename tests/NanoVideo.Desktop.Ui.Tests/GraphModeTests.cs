using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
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
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class GraphModeTests
{
    [AvaloniaFact]
    public async Task InspectorFollowsFilesAndRepeatedNodeSelectionWithoutCrossingGraphBoundaries()
    {
        var root = Directory.CreateTempSubdirectory("nv-graph-selection-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var shader = ShaderGraphs.Create("Sky");
        var vfx = VfxGraphs.Create("Mist");
        var project = new ProjectDocument("Files", 320, 180, new(30)) { Graphs = [shader, vfx] };
        try
        {
            studio.Attach(ProjectCreationService.Create(root.FullName, project));
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var editor = Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]);
            var tree = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            window.ShowPanel(WorkbenchPanel.Properties);
            InspectorCard[] Cards()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return inspector.GetVisualDescendants().OfType<InspectorCard>().ToArray();
            }
            var texture = shader.Graph.Nodes.Single(item => item.Kind == "ShaderTexture");
            studio.OpenGraphFile(shader.Id);
            Assert.Contains(Cards(), card => card.Id == shader.Id && card.Slot == "ShaderStages");
            editor.SelectNode(texture.Id);
            Assert.Contains(Cards(), card => card.Id == texture.Id && card.Slot == "ShaderNode");
            tree.SelectResource(vfx.Id);
            Assert.Contains(Cards(), card => card.Id == vfx.Id && card.Slot == "VfxAsset");
            Assert.Empty(editor.SelectedIds);
            editor.SelectNode(texture.Id);
            Assert.DoesNotContain(Cards(), card => card.Id == vfx.Id);
            Assert.Contains(Cards(), card => card.Id == texture.Id && card.Slot == "ShaderNode");
            editor.ClearSelection();
            Assert.Contains(Cards(), card => card.Id == shader.Id && card.Slot == "ShaderStages");
            var preset = VfxPresets.All[0];
            tree.SelectResource(preset.Id);
            Assert.Contains(Cards(), card => card.Id == preset.Id && card.Slot == "VfxAsset");
            var assetAction = CopyAction();
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBox>(),
                box => box.IsEffectivelyEnabled && !box.IsReadOnly);
            var emit = preset.Graph.Nodes.First(node => node.Kind == "VfxEmit");
            var original = studio.Document;
            ClickStage("VfxOpenNode");
            Assert.False(editor.IsEnabled);
            Assert.Equal(emit.Id, Assert.Single(editor.SelectedIds));
            Assert.Contains(Cards(), card => card.Id == emit.Id && card.Slot == emit.Kind);
            var nodeAction = CopyAction();
            Assert.NotSame(assetAction, nodeAction);
            assetAction.Command!.Execute(null);
            Assert.Same(original, studio.Document);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBox>(),
                box => box.IsEffectivelyEnabled && !box.IsReadOnly);
            ClickStage("VfxCloseNode");
            Assert.Empty(editor.SelectedIds);
            Assert.Contains(Cards(), card => card.Id == preset.Id && card.Slot == "VfxAsset");
            Assert.Same(original, studio.Document);
            Assert.Equal(project.Graphs.Select(item => item.Id), studio.Document.Graphs.Select(item => item.Id));
            CopyAction().Command!.Execute(null);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            var duplicate = Assert.Single(studio.Document.Graphs, graph => graph.Id != shader.Id && graph.Id != vfx.Id);
            Assert.Equal(GraphKind.Vfx, duplicate.Kind);
            Assert.NotEqual(preset.Id, duplicate.Id);
            Assert.True(editor.IsEnabled);

            MenuItem CopyAction()
            {
                var header = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorHeader>());
                var trigger = Assert.Single(header.GetVisualDescendants().OfType<Button>(), b => b.Name == "InspectorMenu");
                Assert.True(trigger.IsEffectivelyVisible && trigger.IsEffectivelyEnabled);
                Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Button>(),
                    button => button.Name == "GraphCopyEdit" || Equals(button.Content, UiLanguage.Get("GraphCopyEdit")));
                var items = Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>();
                return Assert.Single(items, item => item.Name == "GraphCopyEdit" && item.IsEnabled);
            }

            void ClickStage(string name)
            {
                var stage = Cards().Single(card => card.Id == emit.Id && card.Slot == emit.Kind);
                var button = stage.GetVisualDescendants().OfType<Button>().Single(item => item.Name == name);
                button.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
                var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task StageFilterAndBlackboardFollowTheOpenFileAndPreserveTypedSubgraphs()
    {
        var root = Directory.CreateTempSubdirectory("nv-graph-modes-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var graph = ShaderGraphs.Create("Water");
        var subgraph = ShaderGraphs.CreateSubgraph("Tint");
        var ordinary = Subgraphs.Create("Composite");
        var vfx = VfxPresets.All[0];
        var project = new ProjectDocument("Modes", 320, 180, new(30)) { Graphs = [graph, subgraph, ordinary] };
        try
        {
            studio.Attach(ProjectCreationService.Create(root.FullName, project));
            window.Show();
            var editor = Assert.IsType<GraphEditorView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Graph).Body.Content);
            var canvas = editor.Canvas;
            void Open(GraphAsset asset)
            {
                studio.OpenGraphFile(asset.Id);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(asset.Kind, canvas.Mode);
            }
            NodePaletteEntry[] Palette() => NodePaletteEntry.ForProject([], canvas.Graphs, true,
                canvas.Mode, canvas.ShaderStage).Search("").ToArray();
            Open(graph);
            var filter = editor.GetVisualDescendants().OfType<ComboBox>().Single(view => view.Name == "ShaderStageFilter");
            Assert.True(filter.IsVisible);
            Assert.Contains("Texture2D", editor.InputTypes);
            Assert.DoesNotContain("StructuredBuffer", editor.InputTypes);
            Assert.Contains(Palette(), item => item.Kind == "GraphOutput");
            filter.SelectedIndex = 4;
            Assert.Equal(ShaderGraphStage.Subgraph, canvas.ShaderStage);
            Assert.Contains("StructuredBuffer", editor.InputTypes);
            Assert.Contains(Palette(), item => item.Kind == "GraphOutput");
            Assert.DoesNotContain(Palette(), item => item.Kind is "ShaderVertex" or "ShaderPixel" or "ShaderCompute");
            filter.SelectedIndex = 3;
            Assert.Equal(ShaderGraphStage.Compute, canvas.ShaderStage);
            Assert.Contains(Palette(), item => item.Kind == "ShaderComputeBuffer");
            Assert.DoesNotContain(Palette(), item => item.Kind is "VfxBeat" or "ShaderPixel" or "ShaderVertex" or "GraphOutput");
            Assert.Equal(subgraph.Id, Assert.Single(Palette(), item => item.Definition is not null).Definition?.Id);
            Assert.Throws<InvalidDataException>(() => studio.InsertSubgraph(ordinary.Id));
            studio.InsertSubgraph(subgraph.Id);
            var instance = studio.CurrentGraph.Nodes.Single(n => n.Kind == "Subgraph");
            studio.EnterSubgraph(instance.Id);
            Assert.Equal(GraphKind.ShaderSubgraph, canvas.Mode);
            Assert.Null(canvas.ShaderStage);
            Assert.False(filter.IsVisible);
            Assert.Contains("StructuredBuffer", editor.InputTypes);
            Assert.Contains(Palette(), item => item.Kind == "GraphOutput");
            Assert.DoesNotContain(Palette(), item => item.Kind is "ShaderVertex" or "ShaderPixel" or "ShaderCompute");
            Open(ordinary);
            Assert.Contains(Palette(), item => item.Kind == "Blend");
            Assert.DoesNotContain(Palette(), item => item.Kind == "ShaderSample");
            Open(vfx);
            Assert.Contains(Palette(), item => item.Kind == "VfxCollision");
            Assert.DoesNotContain(Palette(), item => item.Kind is "ShaderPixel" or "OnBeat");
            Assert.False(editor.IsEnabled);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }
}
