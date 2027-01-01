using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ShaderInspectorTests
{
    [AvaloniaFact]
    public async Task AnUnopenedPropertyAndItsPinStayWithTheRightGraphAcrossCopiesAndUndo()
    {
        var graph = ShaderGraphs.Create("First");
        var property = ShaderGraphs.Property("Ink", "Vector4", 110, 500);
        var read = GraphBlackboard.Read(property, 390, 500);
        var pixel = graph.Graph.Nodes.Single(node => node.Kind == "ShaderPixel");
        graph = graph with
        {
            Graph = new([.. graph.Graph.Nodes, property, read],
                [.. graph.Graph.Connections.Where(edge => edge.To != pixel.Id), new(read.Id, "value", pixel.Id, "color")])
        };
        var other = graph with { Id = Guid.NewGuid(), Name = "Second" };
        await using var app = new McpStudioFixture(new ProjectDocument("Ink", 64, 64, new(30))
        {
            Graphs = [graph, other]
        });
        var studio = app.Studio;
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var editor = Tool<GraphEditorView>(studio, WorkbenchPanel.Graph);
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        tree.SelectResource(graph.Id);
        Render(studio);
        var stages = Assert.Single(main.GetVisualDescendants().OfType<InspectorCard>(), card => card.Slot == "ShaderStages");
        Assert.Empty(stages.FindControl<StackPanel>("Actions")!.Children);
        Assert.Contains(stages.GetVisualDescendants().OfType<Button>(), button => button.Name == "ShaderSelectNode");
        var menu = Assert.IsType<MenuFlyout>(Button(main, "InspectorMenu").Flyout);
        Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == "ProjectOpen");
        PropertyValue Value(Guid id) => Default(studio.Document.Graphs.Single(g => g.Id == id), property.Id);
        var original = Field(main, "ShaderDefaultR");
        Assert.NotNull(Field(main, "ShaderDefaultColor"));
        Submit(original, "0.625");
        Render(studio);
        Assert.Equal(.625, Value(graph.Id).X);
        Assert.Equal(0, Value(other.Id).X);
        var snapshot = studio.Document;
        Submit(original, "0.75");
        Assert.Same(snapshot, studio.Document);
        Submit(Field(main, "ShaderFieldName"), "baseInk");
        Render(studio);
        Assert.Equal(property.Id, ShaderGraphs.Compile(studio.Document.Graphs.Single(g => g.Id == graph.Id)).Uniforms["baseInk"]);
        Button(main, "InspectorPin").Command!.Execute(null);
        Render(studio);
        var pinned = Assert.Single(studio.Window.Workbench.Inspectors);
        studio.OpenGraphFile(other.Id);
        editor.SelectNode(read.Id);
        Render(studio);
        main.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ShaderSelectNode" && Equals(b.Tag, property.Id))
            .Command!.Execute(null);
        Render(studio);
        Assert.Contains(main.GetVisualDescendants().OfType<InspectorCard>(), card => card.Slot == "ShaderInput" && card.Id == property.Id);
        Submit(Field(main, "ShaderDefaultB"), ".25");
        Render(studio);
        Assert.Equal(.25, Value(other.Id).Z);
        Assert.Equal(0, Value(graph.Id).Z);
        var green = Field(pinned.Body, "ShaderDefaultG");
        var axis = pinned.Body.GetVisualDescendants().OfType<NumericDragLabel>().Single(label => label.Input == green);
        var before = studio.Document;
        axis.Started!();
        axis.Preview!(.875);
        Assert.Same(before, studio.Document);
        axis.Completed!(.875);
        Render(studio);
        Assert.Equal(new PropertyValue(.625, .875, 0, 1), Value(graph.Id));
        Assert.Equal(new PropertyValue(0, 0, .25, 1), Value(other.Id));
        await History(studio, "UndoProject");
        Assert.Equal(0, Value(graph.Id).Y);
        Assert.Equal(.25, Value(other.Id).Z);
        await History(studio, "RedoProject");
        await studio.SaveProjectAsync(token: TestContext.Current.CancellationToken);
        var saved = ProjectStore.Open(studio.File!.Path).Document;
        Assert.Equal(new PropertyValue(.625, .875, 0, 1), Default(saved.Graphs.Single(g => g.Id == graph.Id), property.Id));
        Assert.Equal(new PropertyValue(0, 0, .25, 1), Default(saved.Graphs.Single(g => g.Id == other.Id), property.Id));
    }

    [AvaloniaFact]
    public async Task ExposingAnInputLayerRewiresItsSampleAndBindsTheDroppedImageToTheCompiledMaterial()
    {
        var root = Directory.CreateTempSubdirectory("nv-shader-texture-");
        var token = TestContext.Current.CancellationToken;
        try
        {
            var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, Path.Combine(root.FullName, "still.png"));
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(SKColors.Cyan);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(image.Path, data.ToArray(), token);
            var graph = ShaderGraphs.Create("Texture");
            var texture = graph.Graph.Nodes.Single(n => n.Kind == "ShaderTexture");
            var sample = graph.Graph.Nodes.Single(n => n.Kind == "ShaderSample");
            await using var app = new McpStudioFixture(new ProjectDocument("Texture", 64, 64, new(30))
            {
                Graphs = [graph], Assets = [image]
            });
            var studio = app.Studio;
            var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
            var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
            var editor = Tool<GraphEditorView>(studio, WorkbenchPanel.Graph);
            studio.OpenGraphFile(graph.Id);
            editor.SelectNode(texture.Id);
            studio.Window.ShowPanel(WorkbenchPanel.Properties);
            Render(studio);
            VisualNode Input() => studio.CurrentGraph.Nodes.Single(n => n.Id == texture.Id);
            AssetReferencePicker Picker() => main.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(picker => picker.Picker.Name == "ShaderInputTexture");
            Assert.Empty(main.GetVisualDescendants().OfType<AssetReferencePicker>());
            var menu = Assert.IsType<MenuFlyout>(Button(main, "InspectorMenu").Flyout);
            var expose = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == "ShaderExposeTexture");
            expose.Command!.Execute(null);
            Render(studio);
            Assert.Equal("GraphInput", Input().Kind);
            Assert.Contains(new Connection(texture.Id, "value", sample.Id, "texture"), studio.CurrentGraph.Connections);
            Assert.Equal(DragDropEffects.None, Drop(Picker(), tree.Model.Find(graph.Id)!));
            var stale = tree.Model.Find(image.Id)!;
            Assert.Equal(DragDropEffects.Copy, Drop(Picker(), stale));
            Render(studio);
            Assert.Equal(image.Id, Input().AssetId);
            var published = studio.Document;
            Assert.Equal(image.Id, ShaderGraphs.Compile(published.Graphs.Single()).Material.Textures[ShaderGraphs.UniformName(Input())]);
            Assert.Equal(DragDropEffects.None, Drop(Picker(), stale));
            Assert.Equal(DragDropEffects.Copy, Drop(Picker(), tree.Model.Find(image.Id)!));
            Assert.Same(published, studio.Document);
            await History(studio, "UndoProject");
            Assert.Null(Input().AssetId);
            await History(studio, "UndoProject");
            Assert.Equal("ShaderTexture", Input().Kind);
            Assert.Contains(new Connection(texture.Id, "texture", sample.Id, "texture"), studio.CurrentGraph.Connections);
            await History(studio, "RedoProject");
            await History(studio, "RedoProject");
            editor.SelectNode(sample.Id);
            Render(studio);
            Assert.False(Field(main, "ShaderPort_uvX").IsEffectivelyEnabled);
            Assert.Equal(texture.Id, Assert.IsType<AssetReferenceField>(Picker().Tag).ObjectId);
            var clear = Picker().ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("Clear")));
            clear.Command!.Execute(null);
            Render(studio);
            Assert.Null(Input().AssetId);
            Picker().Picker.SelectedIndex = 1;
            Render(studio);
            await studio.SaveProjectAsync(token: token);
            var reopened = ProjectStore.Open(studio.File!.Path).Document.Graphs.Single();
            Assert.Equal(image.Id, ShaderGraphs.Compile(reopened).Material.Textures[ShaderGraphs.UniformName(Input())]);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task SettingOnlyOneSampleCoordinateToZeroKeepsTheOtherCoordinateAutomatic()
    {
        var graph = ShaderGraphs.Create("UV");
        var sample = graph.Graph.Nodes.Single(node => node.Kind == "ShaderSample");
        var uv = sample.Ports.Single(port => port.Id == "uv");
        var axes = NodeInputs.Components(sample, uv);
        graph = graph with
        {
            Graph = graph.Graph with
            {
                Connections = graph.Graph.Connections.Where(edge => edge.To != sample.Id || edge.Input != uv.Id).ToArray()
            }
        };
        await using var app = new McpStudioFixture(new ProjectDocument("UV", 64, 64, new(30)) { Graphs = [graph] });
        var studio = app.Studio;
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        studio.OpenGraphFile(graph.Id);
        Tool<GraphEditorView>(studio, WorkbenchPanel.Graph).SelectNode(sample.Id);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        Render(studio);
        VisualNode Current() => studio.CurrentGraph.Nodes.Single(node => node.Id == sample.Id);
        var x = Field(main, "ShaderPort_uvX");
        Assert.Equal("nv_uv.x", x.PlaceholderText);
        Submit(x, "0");
        Render(studio);
        Assert.Equal("0", Current().Settings[axes[0].Id]);
        Assert.DoesNotContain(axes[1].Id, Current().Settings.Keys);
        var sources = ShaderGraphs.Compile(studio.Document.Graphs.Single()).Sources.Values;
        Assert.Contains(sources, source => source.Contains("nv_uv.y") && !source.Contains("nv_uv.x"));
        Submit(Field(main, "ShaderPort_uvX"), "");
        Render(studio);
        Assert.DoesNotContain(axes[0].Id, Current().Settings.Keys);
        await History(studio, "UndoProject");
        Assert.Equal("0", Current().Settings[axes[0].Id]);
    }

    [AvaloniaFact]
    public async Task RenamingAComputeResourceKeepsExplicitHistoryReadersAndLeavesAutomaticReadersAlone()
    {
        var graph = ShaderGraphs.Create("Feedback");
        var producer = ShaderGraphs.CreateNode("ShaderComputeBuffer", 0, 500);
        var reader = ShaderGraphs.CreateNode("ShaderBufferHistory", 260, 500) with
        {
            Settings = new() { ["Resource"] = ShaderGraphs.ResourceName(producer) }
        };
        var automatic = ShaderGraphs.CreateNode("ShaderBufferHistory", 260, 670);
        graph = graph with { Graph = graph.Graph with { Nodes = [.. graph.Graph.Nodes, producer, reader, automatic] } };
        await using var app = new McpStudioFixture(new ProjectDocument("Trails", 64, 64, new(60)) { Graphs = [graph] });
        var studio = app.Studio;
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        var editor = Tool<GraphEditorView>(studio, WorkbenchPanel.Graph);
        VisualNode Current(Guid id) => studio.CurrentGraph.Nodes.Single(n => n.Id == id);
        studio.OpenGraphFile(graph.Id);
        editor.SelectNode(producer.Id);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        Render(studio);
        Submit(Field(main, "ShaderPort_count"), "128");
        Render(studio);
        Submit(Field(main, "ShaderFieldResource"), "dots");
        Render(studio);
        Assert.Equal(128, NodeInputs.Value(Current(producer.Id), "count"));
        Assert.Equal("dots", Current(producer.Id).Settings["Resource"]);
        Assert.Equal("dots", Current(reader.Id).Settings["Resource"]);
        Assert.DoesNotContain("Resource", Current(automatic.Id).Settings.Keys);
        editor.SelectNode(reader.Id);
        Render(studio);
        Assert.Equal("dots", main.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "ShaderHistorySource").SelectedItem);
        await History(studio, "UndoProject");
        Assert.Equal(ShaderGraphs.ResourceName(producer), Current(reader.Id).Settings["Resource"]);
        Assert.Equal(128, NodeInputs.Value(Current(producer.Id), "count"));
        await History(studio, "RedoProject");
        Assert.Equal("dots", Current(reader.Id).Settings["Resource"]);
    }

    [Fact]
    public void PropertyNamesUseCompilerRulesAndRespectComputeAndUniformNamespaces()
    {
        var input = ShaderGraphs.Property("Opacity", "Number", 0, 0);
        var compute = ShaderGraphs.CreateNode("ShaderCompute", 0, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Names", new([input, compute], [])) { Kind = GraphKind.Shader };
        var doc = new ProjectDocument("Names", 64, 64, new(30)) { Graphs = [graph] };
        Assert.Equal(ShaderGraphs.UniformName(input), ShaderGraphs.ValidatePropertyName(input));
        Assert.Equal(ShaderGraphs.ResourceName(compute), ShaderGraphs.ValidatePropertyName(compute));
        foreach (var invalid in new[] { "inputLayer", "previous_ink", "nv_private", "invalid key", "CSMain" })
        {
            var bad = ShaderNodeEdits.Setting(input, "Name", invalid);
            Assert.Throws<InvalidDataException>(() => ShaderGraphs.ValidatePropertyName(bad));
            Assert.Throws<InvalidDataException>(() => ShaderNodeEdits.Replace(doc, graph, input, bad));
        }
        var conflict = ShaderNodeEdits.Setting(compute, "Resource", ShaderGraphs.UniformName(input));
        Assert.Throws<InvalidDataException>(() => ShaderNodeEdits.Replace(doc, graph, compute, conflict));
    }

    [AvaloniaFact]
    public async Task FunctionSourceAndSignatureCommitTogetherWithoutBreakingConnectedPorts()
    {
        const string INLINE = "float4 Tint(float4 c) { return c; }";
        const string FILE = "float4 Tint(float4 c) { return float4(c.rgb * .25, c.a); }";
        var script = new ScriptAsset(Guid.NewGuid(), "Shader", "Tint", FILE, []) { Path = "Assets/Tint.hlsl" };
        var function = ShaderGraphs.Function(ShaderGraphs.CreateNode("ShaderFunction", 580, 175), INLINE, "Tint");
        var graph = ShaderGraphs.Create("Water");
        var sample = graph.Graph.Nodes.Single(node => node.Kind == "ShaderSample");
        var pixel = graph.Graph.Nodes.Single(node => node.Kind == "ShaderPixel");
        graph = graph with
        {
            Graph = new([.. graph.Graph.Nodes, function],
                [.. graph.Graph.Connections.Where(edge => edge.To != pixel.Id),
                    new(sample.Id, "value", function.Id, "c"), new(function.Id, "value", pixel.Id, "color")])
        };
        var project = new ProjectDocument("Shader", 64, 64, new(60)) { Graphs = [graph], Scripts = [script] };
        var incompatible = ShaderGraphs.Function(function, "float4 Tint(float y) { return y.xxxx; }", "Tint");
        Assert.Throws<InvalidOperationException>(() => ShaderNodeEdits.Replace(project, graph, function, incompatible));
        await using var app = new McpStudioFixture(project);
        var studio = app.Studio;
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
        studio.OpenGraphFile(graph.Id);
        Tool<GraphEditorView>(studio, WorkbenchPanel.Graph).SelectNode(function.Id);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        Render(studio);
        VisualNode Current() => studio.CurrentGraph.Nodes.Single(n => n.Id == function.Id);
        AssetReferencePicker Picker() => main.GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(picker => picker.Picker.Name == "ShaderFunctionSource");
        Assert.Equal(INLINE, Field(main, "ShaderFieldSource").Text);
        Assert.Equal(DragDropEffects.Copy, Drop(Picker(), tree.Model.Find(script.Id)!));
        Assert.Null(Current().ScriptId);
        Button(main, "ShaderFunctionApply").Command!.Execute(null);
        Render(studio);
        Assert.Equal(script.Id, Current().ScriptId);
        Assert.Empty(Current().Source);
        Assert.Contains(ShaderGraphs.Compile(studio.Document.Graphs.Single(), _ => FILE).Sources.Values, source => source.Contains(FILE));
        Picker().Picker.SelectedIndex = 0;
        Render(studio);
        Assert.Contains(FILE, Field(main, "ShaderFieldSource").Text);
        Button(main, "ShaderFunctionApply").Command!.Execute(null);
        Render(studio);
        Assert.Null(Current().ScriptId);
        Assert.Contains(FILE, Current().Source);
        await History(studio, "UndoProject");
        Assert.Equal(script.Id, Current().ScriptId);
        Assert.Equal(graph.Graph.Connections, studio.CurrentGraph.Connections);
    }

    [AvaloniaFact]
    public async Task ChildGraphChannelsOverrideOnlyTheInstanceAndTexturePortsRequireAParentConnection()
    {
        var child = ShaderGraphs.CreateSubgraph("Palette");
        var input = child.Graph.Nodes.Single(node => node.Kind == "GraphInput");
        var map = ShaderGraphs.Port(true, "Map", "Texture2D", 10, 230);
        child = child with { Graph = child.Graph with { Nodes = [.. child.Graph.Nodes, map] } };
        var parent = ShaderGraphs.Create("Sky");
        var instance = Subgraphs.Instance(child, 500, 350);
        parent = parent with { Graph = parent.Graph with { Nodes = [.. parent.Graph.Nodes, instance] } };
        await using var app = new McpStudioFixture(new ProjectDocument("Child", 64, 64, new(30))
        {
            Graphs = [parent, child]
        });
        var studio = app.Studio;
        var editor = Tool<GraphEditorView>(studio, WorkbenchPanel.Graph);
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        studio.OpenGraphFile(parent.Id);
        editor.SelectNode(instance.Id);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        Render(studio);
        var key = input.Id.ToString("N");
        Submit(Field(main, "ShaderPort_" + key + "Z"), ".375");
        Render(studio);
        var changed = studio.CurrentGraph.Nodes.Single(node => node.Id == instance.Id);
        Assert.Equal(.375, NodeInputs.Channels(changed, changed.Ports.Single(p => p.Id == key)).Z);
        Assert.Equal(0, Default(studio.Document.Graphs.Single(g => g.Id == child.Id), input.Id).Z);
        studio.EnterSubgraph(instance.Id);
        editor.SelectNode(map.Id);
        Render(studio);
        Assert.Equal(GraphKind.ShaderSubgraph, editor.Canvas.Mode);
        Assert.Empty(main.GetVisualDescendants().OfType<AssetReferencePicker>());
        editor.SelectNode(input.Id);
        Render(studio);
        main.GetVisualDescendants().OfType<ComboBox>().Single(choice => choice.Name == "ShaderPortType").SelectedItem = "Number";
        Assert.Equal("Vector4", studio.CurrentGraph.Nodes.Single(node => node.Id == input.Id).Ports.Single().Type);
        Assert.Equal(child.Graph.Connections, studio.CurrentGraph.Connections);
    }

    private static PropertyValue Default(GraphAsset graph, Guid id)
    {
        Assert.True(GraphInputDefaults.TryGet(graph.Graph.Nodes.Single(n => n.Id == id), out var value));
        return value;
    }

    private static T Tool<T>(StudioController studio, WorkbenchPanel panel) where T : Control =>
        Assert.IsType<T>(studio.Window.Workbench.Tools.Single(item => item.Panel == panel).Body.Content);

    private static TextBox Field(Control root, string name) =>
        root.GetVisualDescendants().OfType<TextBox>().Single(input => input.Name == name);

    private static Button Button(Control root, string name) =>
        root.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);

    private static void Submit(TextBox field, string text)
    {
        field.Text = text;
        field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }

    private static DragDropEffects Drop(AssetReferencePicker picker, AssetTreeRow row)
    {
        using var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
        var args = new DragEventArgs(DragDrop.DropEvent, transfer, picker, default, KeyModifiers.None);
        picker.RaiseEvent(args);
        Assert.True(args.Handled);
        return args.DragEffects;
    }

    private static async Task History(StudioController studio, string id)
    {
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(command => command.Id == id).Command)
            .ExecuteAsync(null);
        Render(studio);
    }

    private static void Render(StudioController studio)
    {
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        foreach (var child in studio.Window.OwnedWindows)
        {
            child.UpdateLayout();
        }
    }
}
