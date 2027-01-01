using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class GraphNavigationPerformanceTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public async Task EditingTimelineClipsReusesTheOpenGraphPaletteAndBreadcrumb()
    {
        var parent = EffectGraphs.Create(GraphKind.Generator, "Parent");
        var filters = Enumerable.Range(0, 8).Select(i => EffectGraphs.Create(GraphKind.Filter, $"Filter {i}")).ToArray();
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Timeline edits") with
        {
            Graphs = [parent, .. filters]
        });
        var studio = app.Studio;
        var tools = studio.Window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        editor.InsertLayer(ClipKind.Text);
        var clipId = editor.Selection.ClipId!.Value;
        studio.OpenGraphFile(parent.Id);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var graph = Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]);
        Button Root() => graph.Navigator.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Tag is Guid[] { Length: 0 });
        var candidates = graph.Canvas.Graphs;
        var breadcrumb = Root();
        Assert.Equal(filters.Length, candidates.Length);
        var palettes = 0;
        var breadcrumbs = 0;
        for (var i = 0; i < 8; i++)
        {
            editor.ChangeText(clipId, $"Title {i}");
            if (!ReferenceEquals(candidates, graph.Canvas.Graphs))
            {
                palettes++;
                candidates = graph.Canvas.Graphs;
            }
            var current = Root();
            if (!ReferenceEquals(breadcrumb, current))
            {
                breadcrumbs++;
                breadcrumb = current;
            }
        }
        output.WriteLine($"8 timeline edits, {filters.Length} candidates: {palettes} palette and {breadcrumbs} breadcrumb rebuilds");
        Assert.Equal("Title 7", studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == clipId).Text!.Content);
        Assert.Equal((0, 0), (palettes, breadcrumbs));
        studio.Edit(studio.Document with { FrameRate = new(48) });
        Assert.Equal(studio.Document.FrameRate, graph.Canvas.TimeRate);
        Assert.Same(candidates, graph.Canvas.Graphs);
        Assert.Same(breadcrumb, Root());
    }

    [AvaloniaFact]
    public async Task GraphEditsUndoAndNavigationRefreshCandidatesAndInputs()
    {
        var parent = EffectGraphs.Create(GraphKind.Generator, "Parent");
        var filter = EffectGraphs.Create(GraphKind.Filter, "Filter");
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Graph edits") with
        {
            Graphs = [parent, filter]
        });
        var studio = app.Studio;
        var graph = Assert.IsType<GraphEditorView>(studio.Window.Workbench.Tools
            .Single(tool => tool.Panel == WorkbenchPanel.Graph).Body.Content);
        studio.OpenGraphFile(parent.Id);
        studio.InsertSubgraph(filter.Id);
        var call = Assert.Single(studio.CurrentGraph.Nodes, node => node.GraphId == filter.Id);
        var input = Assert.Single(call.Ports, port => !port.IsOutput);
        var original = Assert.Single(graph.Canvas.Graphs);
        var renamed = original with
        {
            Name = "Renamed",
            Graph = original.Graph with
            {
                Nodes = original.Graph.Nodes.Select(node => node.Kind == "GraphInput" ? node with { Label = "Source" } : node).ToArray()
            }
        };
        studio.Edit(studio.Document with
        {
            Graphs = studio.Document.Graphs.Select(asset => asset.Id == filter.Id ? renamed : asset).ToArray()
        });
        string InputLabel() => studio.CurrentGraph.Nodes.Single(node => node.Id == call.Id).Ports.Single(port => port.Id == input.Id).Name;
        Assert.Equal(renamed.Name, Assert.Single(graph.Canvas.Graphs).Name);
        Assert.Equal("Source", InputLabel());
        var undo = studio.Window.Commands.Single(command => command.Id == "UndoProject");
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(undo.Command).ExecuteAsync(null);
        Assert.Equal(original.Name, Assert.Single(graph.Canvas.Graphs).Name);
        Assert.Equal(input.Name, InputLabel());
        studio.EnterSubgraph(call.Id);
        Assert.Equal(GraphKind.Filter, graph.Canvas.Mode);
        Assert.Empty(graph.Canvas.Graphs);
        studio.Attach(studio.File!);
        Assert.False(graph.IsEnabled);
        Assert.Empty(studio.CurrentGraph.Nodes);
        studio.OpenGraphFile(parent.Id);
        Assert.Equal(filter.Id, Assert.Single(graph.Canvas.Graphs).Id);
    }
}
