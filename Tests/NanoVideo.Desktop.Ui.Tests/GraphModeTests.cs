using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class GraphModeTests
{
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
