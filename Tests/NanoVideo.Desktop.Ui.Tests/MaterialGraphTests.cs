using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialGraphTests
{
    [AvaloniaFact]
    public async Task InsertConnectsMaterialAndInspectorFiltersPropertyDimensions()
    {
        var root = Directory.CreateTempSubdirectory("nv-graph-material-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var shader = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), shader);
        var alternative = asset with { Id = Guid.NewGuid() };
        var load = NodeCatalog.Create("LoadMaterial", 0, 330) with { MaterialId = asset.Id };
        var scalar = NodeCatalog.Create("SetMaterialFloat", 260, 330);
        var pair = NodeCatalog.Create("SetMaterialVector", 520, 330);
        var filter = EffectGraphs.Create(GraphKind.Filter, "Edit");
        filter = filter with
        {
            Graph = new([.. filter.Graph.Nodes, load, scalar, pair], [.. filter.Graph.Connections,
                new(load.Id, "material", scalar.Id, "material"), new(scalar.Id, "material", pair.Id, "material")])
        };
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("material") with
        {
            Graphs = [filter],
            Scripts = [new(shader, "Shader", "Tint", """
                float amount;
                float2 channels;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    return float4(amount, channels.x, channels.y, 1.0);
                }
                """, []) { Path = "Assets/Tint.hlsl" }],
            Resources = [new(asset.Id, "Assets/Tint.nvmat", JsonSerializer.Serialize(asset)),
                new(alternative.Id, "Assets/Other.nvmat", JsonSerializer.Serialize(alternative))]
        });
        try
        {
            studio.Attach(project);
            window.Show();
            studio.OpenGraphFile(filter.Id);
            await studio.ResourceCommandAsync("Insert", asset.Id);
            var graph = studio.CurrentGraph;
            var apply = Assert.Single(graph.Nodes, n => n.Kind == "ApplyMaterial");
            var link = Assert.Single(graph.Connections, c => c.To == apply.Id && c.Input == "material");
            var inserted = Assert.Single(graph.Nodes, n => n.Id == link.From);
            Assert.Equal("LoadMaterial", inserted.Kind);
            Assert.Equal(asset.Id, inserted.MaterialId);
            Assert.Equal("material", link.Output);
            var editor = Assert.IsType<GraphEditorView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Graph).Body.Content);
            Assert.Contains(inserted.Id, editor.SelectedIds);
            var panel = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Body;
            window.ShowPanel(WorkbenchPanel.Properties);
            void Save()
            {
                panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, UiLanguage.Get("Properties")))
                    .Command!.Execute(null);
            }
            using var capture = window.CaptureRenderedFrame();
            var choice = panel.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "GraphMaterial");
            Assert.Equal(asset.Id, Assert.IsType<ComboBoxItem>(choice.SelectedItem).Tag);
            choice.SelectedItem = choice.Items.OfType<ComboBoxItem>().Single(c => Equals(c.Tag, alternative.Id));
            Save();
            Assert.Equal(alternative.Id, studio.CurrentGraph.Nodes.Single(n => n.Id == inserted.Id).MaterialId);
            foreach (var (id, name) in new[] { (scalar.Id, "amount"), (pair.Id, "channels") })
            {
                editor.SelectNode(id);
                using var frame = window.CaptureRenderedFrame();
                var field = panel.GetVisualDescendants().OfType<AutoCompleteBox>().Single(c => c.Name == "GraphMaterialProperty");
                Assert.Equal(name, Assert.Single(Assert.IsType<string[]>(field.ItemsSource)));
                Save();
                Assert.Equal(name, studio.CurrentGraph.Nodes.Single(n => n.Id == id).Settings["Property"]);
            }
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }
}
