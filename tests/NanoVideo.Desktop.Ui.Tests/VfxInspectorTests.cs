using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VfxInspectorTests
{
    [AvaloniaFact]
    public async Task AnUnopenedAssetAndItsPinWriteOnlyTheirGraphAndShareHistoryWithNodeEdits()
    {
        var first = VfxGraphs.Create("Emitter");
        // Copies preserve the local IDs. A node ID alone cannot identify the file being inspected.
        var other = first with { Id = Guid.NewGuid(), Name = "Copy" };
        await using var app = new McpStudioFixture(new ProjectDocument("Particles", 320, 180, new(30))
        {
            Graphs = [first, other]
        });
        var studio = app.Studio;
        var token = TestContext.Current.CancellationToken;
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var window = studio.Window;
        var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
        var editor = Tool<GraphEditorView>(studio, WorkbenchPanel.Graph);
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        VfxSettings Sample(Guid graph) => VfxGraphs.Compile(studio.Document.Graphs.Single(item => item.Id == graph),
            studio.Document.Graphs).Evaluate(0);
        window.ShowPanel(WorkbenchPanel.Properties);
        tree.SelectResource(first.Id);
        Render(window);
        Assert.Contains(main.GetVisualDescendants().OfType<InspectorCard>(), item => item.Id == first.Id && item.Slot == "VfxAsset");
        Submit(main, "Vfx_rate", "48");
        Render(window);
        Assert.Equal(48, Sample(first.Id).Rate);
        Assert.Equal(30, Sample(other.Id).Rate);
        main.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorPin").Command!.Execute(null);
        Render(window);
        var pin = Assert.Single(window.Workbench.Inspectors);
        studio.OpenGraphFile(other.Id);
        editor.SelectNode(other.Graph.Nodes.Single(node => node.Kind == "VfxMotion").Id);
        Render(window);
        Assert.Single(main.GetVisualDescendants().OfType<InspectorCard>(), item => item.Slot == "VfxMotion");
        Submit(main, "Vfx_gravity_X", "0.875");
        Render(window);
        Assert.Equal(.875, Sample(other.Id).Gravity.X);
        Assert.Equal(0, Sample(first.Id).Gravity.X);
        var capacity = Field(pin.Body, "Vfx_capacity");
        var drag = pin.Body.GetVisualDescendants().OfType<NumericDragLabel>().Single(label => label.Input == capacity);
        var previous = studio.Document;
        drag.Started!();
        drag.Preview!(250);
        Assert.Same(previous, studio.Document);
        drag.Completed!(250);
        Render(window);
        Assert.Equal(250, Sample(first.Id).Capacity);
        Assert.Equal(4096, Sample(other.Id).Capacity);
        Assert.Equal(.875, Sample(other.Id).Gravity.X);
        await History(studio, "UndoProject");
        Assert.Equal(4096, Sample(first.Id).Capacity);
        Assert.Equal(48, Sample(first.Id).Rate);
        Assert.Equal(.875, Sample(other.Id).Gravity.X);
        await History(studio, "RedoProject");
        Assert.Equal(250, Sample(first.Id).Capacity);
        await studio.SaveProjectAsync(token: token);
        var reopened = ProjectStore.Open(studio.File!.Path);
        Assert.Equal(250, VfxGraphs.Compile(reopened.Document.Graphs.Single(item => item.Id == first.Id), []).Evaluate(0).Capacity);
        Assert.Equal(.875, VfxGraphs.Compile(reopened.Document.Graphs.Single(item => item.Id == other.Id), []).Evaluate(0).Gravity.X);
    }

    [AvaloniaFact]
    public async Task PublicDefaultsAndPartialConnectionsDriveTheCompiledGraphWithoutOverwritingWires()
    {
        var source = VfxGraphs.Create("Weather");
        var motion = source.Graph.Nodes.Single(node => node.Kind == "VfxMotion");
        var emit = source.Graph.Nodes.Single(node => node.Kind == "VfxEmit");
        var number = GraphModes.Input("Intensity", "Number", 0, 480, 7);
        var vector = GraphModes.Input("Draft", "Vector2", 250, 480);
        var wire = new Connection(number.Id, "value", emit.Id, "rate");
        var axis = new Connection(vector.Id, "value.X", motion.Id, "gravity.X");
        var asset = source with { Graph = new([.. source.Graph.Nodes, number, vector], [.. source.Graph.Connections, wire, axis]) };
        await using var app = new McpStudioFixture(new ProjectDocument("Fields", 320, 180, new(30)) { Graphs = [asset] });
        var studio = app.Studio;
        var window = studio.Window;
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        window.ShowPanel(WorkbenchPanel.Properties);
        Tool<AssetTreeView>(studio, WorkbenchPanel.Assets).SelectResource(asset.Id);
        Render(window);
        Assert.DoesNotContain(main.GetVisualDescendants().OfType<TextBox>(), box =>
            box.Name is "Vfx_rate" or "Vfx_gravity_X");
        Assert.Contains(main.GetVisualDescendants().OfType<Grid>(), grid =>
            grid.Name == "VfxConnected_rate" && Equals(grid.Tag, number.Id));
        Assert.Contains(main.GetVisualDescendants().OfType<Grid>(), grid =>
            grid.Name == "VfxConnected_gravity_X" && Equals(grid.Tag, vector.Id));
        Submit(main, $"Vfx_Input_{number.Id:N}", "20");
        Render(window);
        Submit(main, $"Vfx_Input_{vector.Id:N}_X", "-0.25");
        Render(window);
        Submit(main, "Vfx_gravity_Y", "0.65");
        Render(window);
        var edited = Assert.Single(studio.Document.Graphs);
        var settings = VfxGraphs.Compile(edited, []).Evaluate(0);
        Assert.Equal(20, settings.Rate);
        Assert.Equal(new Vector2(-.25, .65), settings.Gravity);
        Assert.Contains(wire, edited.Graph.Connections);
        Assert.Contains(axis, edited.Graph.Connections);
        Assert.DoesNotContain("gravity.X", edited.Graph.Nodes.Single(node => node.Id == motion.Id).Settings.Keys);
        await History(studio, "UndoProject");
        Assert.Equal(new Vector2(-.25, 0), VfxGraphs.Compile(studio.Document.Graphs.Single(), []).Evaluate(0).Gravity);
    }

    [AvaloniaFact]
    public async Task SpriteAndMaterialDropsInsertRealSourcesAndWiresInOneUndoableEditEach()
    {
        var root = Directory.CreateTempSubdirectory("nv-vfx-sprite-");
        var token = TestContext.Current.CancellationToken;
        try
        {
            var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, Path.Combine(root.FullName, "sprite.png"));
            using var bitmap = new SKBitmap(24, 24);
            bitmap.Erase(SKColors.Aquamarine);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(image.Path, data.ToArray(), token);
            var graph = VfxGraphs.Create("Particles");
            var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Tint", NodeCatalog.Create("Shader", 0, 0).Source!, [])
            {
                Path = "Assets/Tint.hlsl"
            };
            var material = new MaterialAsset(Guid.NewGuid(), shader.Id);
            await using var app = new McpStudioFixture(new ProjectDocument("Textures", 320, 180, new(30))
            {
                Graphs = [graph], Assets = [image], Scripts = [shader],
                Resources = [new(material.Id, "Assets/Tint.nvmat", JsonSerializer.Serialize(material))]
            });
            var studio = app.Studio;
            var window = studio.Window;
            var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
            var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
            studio.OpenGraphFile(graph.Id);
            var draw = graph.Graph.Nodes.Single(node => node.Kind == "VfxDraw");
            Tool<GraphEditorView>(studio, WorkbenchPanel.Graph).SelectNode(draw.Id);
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            AssetReferencePicker Slot(string key) => main.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(picker => picker.Picker.Name == "Vfx_" + key);
            DragDropEffects Drop(string key, Guid id)
            {
                var target = Slot(key);
                using var transfer = new DataTransfer();
                transfer.Add(DataTransferItem.Create(AssetTreeView.RowFormat, tree.Model.Find(id)!));
                var args = new DragEventArgs(DragDrop.DropEvent, transfer, target, default, KeyModifiers.None);
                target.RaiseEvent(args);
                Render(window);
                return args.DragEffects;
            }
            VfxSettings Evaluate() => VfxGraphs.Compile(studio.Document.Graphs.Single(), []).Evaluate(0);
            var initial = studio.Document;
            Assert.Equal(DragDropEffects.None, Drop("texture", material.Id));
            Assert.Same(initial, studio.Document);
            Assert.Equal(DragDropEffects.Copy, Drop("texture", image.Id));
            Assert.Equal(image.Id, Evaluate().TextureId);
            Assert.Equal(image.Id, Assert.IsType<AssetReferenceField>(Slot("texture").Tag).AssetId);
            Assert.Equal(DragDropEffects.Copy, Drop("material", material.Id));
            Assert.Equal(material.Id, Evaluate().Material?.MaterialId);
            Assert.Equal(graph.Graph.Nodes.Length + 2, studio.CurrentGraph.Nodes.Length);
            Assert.Equal(graph.Graph.Connections.Length + 2, studio.CurrentGraph.Connections.Length);
            Slot("material").Picker.SelectedIndex = 0;
            Render(window);
            Assert.Null(Evaluate().Material);
            Assert.Equal(material.Id, studio.CurrentGraph.Nodes.Single(node => node.Kind == "LoadMaterial").MaterialId);
            await History(studio, "UndoProject");
            Assert.Equal(material.Id, Evaluate().Material?.MaterialId);
            await History(studio, "UndoProject");
            Assert.Null(Evaluate().Material);
            Assert.Equal(image.Id, Evaluate().TextureId);
            Assert.Equal(graph.Graph.Nodes.Length + 1, studio.CurrentGraph.Nodes.Length);
            await History(studio, "UndoProject");
            Assert.Null(Evaluate().TextureId);
            Assert.Equal(graph.Graph.Nodes.Length, studio.CurrentGraph.Nodes.Length);
            await History(studio, "RedoProject");
            await History(studio, "RedoProject");
            await studio.SaveProjectAsync(token: token);
            var saved = VfxGraphs.Compile(ProjectStore.Open(studio.File!.Path).Document.Graphs.Single(), []).Evaluate(0);
            Assert.Equal(image.Id, saved.TextureId);
            Assert.Equal(material.Id, saved.Material?.MaterialId);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task CollisionTrailAndColorEditorsPreserveSharedImageAndMarkerSources()
    {
        var graph = VfxGraphs.Create("Dust");
        var motion = graph.Graph.Nodes.Single(node => node.Kind == "VfxMotion");
        var draw = graph.Graph.Nodes.Single(node => node.Kind == "VfxDraw");
        var emitter = graph.Graph.Nodes.Single(node => node.Kind == "VfxEmit");
        var collision = NodeCatalog.Create("VfxCollision", 820, 440);
        var trail = NodeCatalog.Create("VfxTrail", 1120, 440);
        var image = NodeCatalog.Create("Image", 620, 720);
        var trigger = NodeCatalog.Create("VfxMarker", 240, 480);
        var marker = new TimelineMarker(Guid.NewGuid(), "Beat", 0, MarkerKind.Point);
        graph = graph with
        {
            Graph = new([.. graph.Graph.Nodes, collision, trail, image, trigger],
            [
                .. graph.Graph.Connections.Where(edge => edge.To != draw.Id),
                new(motion.Id, "particles", collision.Id, "particles"),
                new(collision.Id, "particles", trail.Id, "particles"),
                new(trail.Id, "particles", draw.Id, "particles"),
                new(image.Id, "layer", collision.Id, "mask"),
                new(image.Id, "layer", draw.Id, "texture"),
                new(trigger.Id, "events", emitter.Id, "events")
            ])
        };
        await using var app = new McpStudioFixture(new ProjectDocument("Links", 160, 90, new(30))
        {
            Graphs = [graph], Sequence = new() { Markers = [marker] }
        });
        var studio = app.Studio;
        var window = studio.Window;
        window.ShowPanel(WorkbenchPanel.Properties);
        Tool<AssetTreeView>(studio, WorkbenchPanel.Assets).SelectResource(graph.Id);
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        Render(window);
        Assert.Single(main.GetVisualDescendants().OfType<AssetReferencePicker>(), picker => picker.Picker.Name == "Vfx_Image");
        Assert.DoesNotContain(main.GetVisualDescendants().OfType<AssetReferencePicker>(),
            picker => picker.Picker.Name is "Vfx_texture" or "Vfx_mask");
        Assert.Equal(["VfxConnected_mask", "VfxConnected_texture"], main.GetVisualDescendants().OfType<Grid>()
            .Where(grid => Equals(grid.Tag, image.Id)).Select(grid => grid.Name).Order(StringComparer.Ordinal));
        var picker = main.GetVisualDescendants().OfType<ComboBox>().Single(item => item.Name == "Vfx_marker");
        picker.SelectedIndex = 1;
        Render(window);
        var kill = main.GetVisualDescendants().OfType<CheckBox>().Single(item => item.Name == "Vfx_kill");
        kill.IsChecked = true;
        kill.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(window);
        Submit(main, "Vfx_bounce", "0.3");
        Render(window);
        Submit(main, "Vfx_duration", "0.26");
        Render(window);
        Submit(main, "Vfx_startColor", "#FF4466BB");
        Render(window);
        Submit(main, "Vfx_endColor", "#11445566");
        Render(window);
        var current = studio.Document.Graphs.Single();
        var settings = VfxGraphs.Compile(current, []).Evaluate(0, new()
        {
            Markers = (node, _, _) => node.AssetId == marker.Id ? 2 : 0
        });
        Assert.Equal(2, settings.Triggered);
        Assert.True(settings.KillOnCollision);
        Assert.Equal(.3, settings.Restitution);
        Assert.Equal(.26, settings.TrailSeconds.TotalSeconds);
        Assert.Equal(0xFF4466BBu, settings.Color);
        Assert.Equal(0x11445566u, settings.EndColor);
        Assert.Equal(["mask", "texture"], current.Graph.Connections.Where(edge => edge.From == image.Id)
            .Select(edge => edge.Input).Order(StringComparer.Ordinal));
        var source = current.Graph.Nodes.Single(node => node.Kind == "VfxColor");
        Submit(main, "Vfx_red", "0.267");
        Render(window);
        Submit(main, "Vfx_endColor", "#AA442255");
        Render(window);
        var recolored = studio.Document.Graphs.Single();
        var updated = Assert.Single(recolored.Graph.Nodes, node => node.Kind == "VfxColor");
        Assert.Equal(source.Id, updated.Id);
        Assert.Equal(.267, NodeInputs.Value(updated, "red"));
        Assert.Equal(0xAA442255u, VfxGraphs.Compile(recolored, []).Evaluate(0).EndColor);
        await History(studio, "UndoProject");
        Assert.Equal(settings.EndColor, VfxGraphs.Compile(studio.Document.Graphs.Single(), []).Evaluate(0).EndColor);
        await History(studio, "UndoProject");
        await History(studio, "UndoProject");
        var reset = VfxGraphs.Compile(studio.Document.Graphs.Single(), []).Evaluate(0);
        Assert.Equal(0x004466BBu, reset.EndColor);
    }

    private static T Tool<T>(StudioController studio, WorkbenchPanel panel) where T : Control =>
        Assert.IsType<T>(studio.Window.Workbench.Tools.Single(item => item.Panel == panel).Body.Content);

    private static TextBox Field(Control panel, string name) =>
        panel.GetVisualDescendants().OfType<TextBox>().Single(input => input.Name == name);

    private static void Submit(Control panel, string key, string text)
    {
        var input = Field(panel, key);
        Assert.True(input.IsEffectivelyEnabled);
        input.Text = text;
        input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }

    private static async Task History(StudioController studio, string command)
    {
        var action = studio.Window.Commands.Single(item => item.Id == command);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(action.Command).ExecuteAsync(null);
        Render(studio.Window);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        foreach (var child in window.OwnedWindows)
        {
            child.UpdateLayout();
        }
    }
}
