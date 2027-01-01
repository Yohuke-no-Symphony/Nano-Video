using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class NodeEditorTests
{
    [AvaloniaFact]
    public void AllBuiltInNodesAndOperationsUseLocalizedLabelsAndKeepTheirKeys()
    {
        var original = UiLanguage.Current;
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                var entries = NodePaletteEntry.Root.Search("").ToArray();
                foreach (var kind in NodeCatalog.Kinds.Keys)
                {
                    var title = pack.Strings[NodeLabels.KindId(kind)];
                    var operations = NodeInputs.Operations(kind);
                    if (operations.Count == 0)
                    {
                        Assert.Equal(title, Assert.Single(entries, item => item.Kind == kind).Title);
                        continue;
                    }
                    foreach (var key in operations.Keys)
                    {
                        var label = pack.Strings[NodeLabels.OperationId(kind, key)];
                        Assert.Equal(label, Assert.Single(entries, item => item.Kind == kind && item.Operation == key).Title);
                        var node = NodeCatalog.Create(kind, 0, 0) with { Label = "图层" };
                        node.Settings["Operation"] = key;
                        var card = Assert.Single(new GraphScene(new([node], [])).Cards);
                        Assert.Equal(node.Label, card.Title);
                        Assert.Equal(label, Assert.Single(card.Fields, field => field.IsOperation).Display);
                        Assert.Equal(key, NodeInputs.Operation(node));
                    }
                }
                foreach (var key in Backdrop.Modes.Keys)
                {
                    Assert.NotEmpty(pack.Strings[NodeLabels.OperationId("Backdrop", key)]);
                }
            }
        }
        finally
        {
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void LocalizedPaletteKeepsGraphNamesAndChildGraphRules()
    {
        var original = UiLanguage.Current;
        var graph = Subgraphs.Create("添加节点");
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                var palette = NodePaletteEntry.ForProject([], [graph], child: true);
                Assert.Equal(pack.Strings["NodePalette"], palette.Title);
                Assert.Contains(palette.Children, item => item.Title == pack.Strings["NodeLogicAndFlow"]);
                var entries = palette.Search("").ToArray();
                Assert.DoesNotContain(entries, item => item.Kind == "Output");
                Assert.Equal(pack.Strings["GraphInput"], Assert.Single(entries, item => item.Kind == "GraphInput").Title);
                Assert.Equal(graph.Name, Assert.Single(entries, item => item.Definition == graph).Title);
            }
        }
        finally
        {
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void FitsDefaultGraphAndCommitsOneEditPerDragAtAnyZoom()
    {
        var graph = NodeCatalog.Default();
        var (window, editor) = Open(graph);
        try
        {
            var canvas = editor.Canvas;
            var visible = new Rect(canvas.Bounds.Size);
            Assert.All(canvas.Scene.Cards, card =>
            {
                Assert.True(visible.Contains(canvas.ToScreen(card.Bounds.TopLeft)));
                Assert.True(visible.Contains(canvas.ToScreen(card.Bounds.BottomRight)));
            });
            List<NodeGraph> edits = [];
            editor.Edited += edits.Add;
            var node = graph.Nodes[0];
            var start = At(editor, window, new(node.X + 60, node.Y + 12));
            var initial = canvas.Zoom;
            window.MouseWheel(start, new Vector(0, 1));
            Assert.True(canvas.Zoom > initial);
            var offset = new Vector(54, 28);
            Drag(window, start, start + offset);
            var moved = Assert.Single(edits);
            Assert.Equal(node.X + offset.X / canvas.Zoom, moved.Nodes[0].X, 5);
            Assert.Equal(node.Y + offset.Y / canvas.Zoom, moved.Nodes[0].Y, 5);
            editor.SetGraph(moved with { Nodes = [.. moved.Nodes] });
            Assert.Equal(node.Id, Assert.Single(editor.SelectedIds));
            var beforePan = canvas.ToScreen(default);
            Drag(window, start, start + offset, MouseButton.Middle);
            Assert.NotEqual(beforePan, canvas.ToScreen(default));
            Assert.Single(edits);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ConnectsByPortIdentityAndDisconnectsBySecondaryClick()
    {
        var audio = NodeCatalog.Create("Audio", 0, 0);
        var spectrum = NodeCatalog.Create("Spectrum", 240, 0);
        var (window, editor) = Open(new([audio, spectrum], []));
        try
        {
            List<NodeGraph> edits = [];
            editor.Edited += edits.Add;
            var output = editor.Canvas.Scene.Socket(audio.Id, "audio", true)!;
            var input = editor.Canvas.Scene.Socket(spectrum.Id, "audio", false)!;
            var start = At(editor, window, output.Position);
            var end = At(editor, window, input.Position);
            Drag(window, start, end);
            var graph = Assert.Single(edits);
            Assert.Equal(new Connection(audio.Id, "audio", spectrum.Id, "audio"), Assert.Single(graph.Connections));
            var offset = new Vector(12, 8);
            window.MouseDown(end, MouseButton.Middle, RawInputModifiers.Alt);
            window.MouseMove(end + offset);
            window.MouseUp(end + offset, MouseButton.Middle);
            Assert.Single(edits);
            Assert.Equal(end + offset, At(editor, window, input.Position));
            end += offset;
            window.MouseDown(end, MouseButton.Right);
            window.MouseUp(end, MouseButton.Right);
            Assert.Equal(2, edits.Count);
            Assert.Empty(edits[^1].Connections);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ConnectingDimsOnlyUnavailableCardsAndPortsUntilCancelled()
    {
        var source = NodeCatalog.Create("Map", 0, 0);
        var mixed = NodeCatalog.Create("Bars", 240, 0);
        var other = NodeCatalog.Create("Spectrum", 480, 0);
        var (window, editor) = Open(new([source, mixed, other], []));
        try
        {
            var canvas = editor.Canvas;
            var start = canvas.Scene.Socket(source.Id, "value", true)!.Position;
            var target = canvas.Scene.Socket(mixed.Id, "energy", false)!.Position;
            var incompatible = canvas.Scene.Socket(mixed.Id, "series", false)!.Position;
            var sameDirection = canvas.Scene.Socket(mixed.Id, "layer", true)!.Position;
            var title = new Vector(12, NodeCard.HEADER / 2);
            var availableCard = canvas.Scene.Cards[1].Bounds.TopLeft + title;
            var unavailableCard = canvas.Scene.Cards[2].Bounds.TopLeft + title;
            using var before = Capture(window);
            window.MouseDown(At(editor, window, start), MouseButton.Left);
            var cursor = At(editor, window, new(215, 110));
            window.MouseMove(cursor);
            using var dragging = Capture(window);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            using var after = Capture(window);
            window.MouseUp(cursor, MouseButton.Left);

            Verify(start, false);
            Verify(target, false);
            Verify(availableCard, false);
            Verify(incompatible, true);
            Verify(sameDirection, true);
            Verify(unavailableCard, true);

            void Verify(Point point, bool dimmed)
            {
                var screen = At(editor, window, point);
                var x = (int)screen.X;
                var y = (int)screen.Y;
                var original = before.GetPixel(x, y);
                var current = dragging.GetPixel(x, y);
                Assert.Equal(original, after.GetPixel(x, y));
                if (dimmed)
                {
                    Assert.True(Brightness(current) < Brightness(original) * .75, $"未压暗 {point}，{original} → {current}");
                }
                else
                {
                    Assert.InRange(Math.Abs(Brightness(original) - Brightness(current)), 0, 6);
                }
            }

            static int Brightness(SKColor color) => color.Red + color.Green + color.Blue;
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void InvalidDropsPreserveExistingInputAndReverseDragCanReplaceIt()
    {
        var first = NodeCatalog.Create("Map", 0, 0);
        var second = NodeCatalog.Create("Map", 240, 0);
        var other = NodeCatalog.Create("Energy", 0, 110);
        var image = NodeCatalog.Create("Image", 240, 110);
        var (window, editor) = Open(new([first, second, other, image],
            [new(first.Id, "value", second.Id, "energy")]));
        try
        {
            List<NodeGraph> edits = [];
            editor.Edited += edits.Add;
            Point Port(VisualNode node, string id, bool output) =>
                At(editor, window, editor.Canvas.Scene.Socket(node.Id, id, output)!.Position);
            var input = Port(second, "energy", false);
            var output = Port(second, "value", true);
            Drag(window, input, Port(other, "audio", false));
            Drag(window, Port(image, "layer", true), input);
            Drag(window, output, input);
            Drag(window, output, Port(first, "energy", false));
            Assert.Empty(edits);
            Drag(window, input, Port(other, "energy", true));
            Assert.Equal(new Connection(other.Id, "energy", second.Id, "energy"),
                Assert.Single(Assert.Single(edits).Connections));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MarqueeGroupsNodesAndExposesOnlyBoundaryAndFreePorts()
    {
        var first = NodeCatalog.Create("Audio", 0, 0);
        var second = NodeCatalog.Create("Spectrum", 220, 0);
        var third = NodeCatalog.Create("Bars", 440, 0);
        NodeGraph graph = new([first, second, third],
            [new(first.Id, "audio", second.Id, "audio"), new(second.Id, "series", third.Id, "series")]);
        var (window, editor) = Open(graph);
        try
        {
            List<NodeGraph> edits = [];
            editor.Edited += edits.Add;
            Drag(window, At(editor, window, new(-12, -12)), At(editor, window, new(400, 73)));
            Assert.Equal(2, editor.SelectedIds.Count);
            window.KeyPress(Key.G, RawInputModifiers.Control, PhysicalKey.G, null);
            var group = Assert.Single(editor.Canvas.Scene.Cards, card => card.Grouped);
            Assert.Equal(2, group.Members.Length);
            Assert.Equal("series", Assert.Single(group.Sockets).Port.Id);
            Assert.Equal(graph.Connections, Assert.Single(edits).Connections);
            window.KeyPress(Key.G, RawInputModifiers.Control, PhysicalKey.G, null);
            Assert.Equal(3, editor.Canvas.Scene.Cards.Length);
            window.KeyPress(Key.G, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.G, null);
            Assert.All(edits[^1].Nodes, node => Assert.Null(node.GroupId));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AddsCodeNodeAndRequestsItsSourceOnDoubleClick()
    {
        var (window, editor) = Open(new([], []));
        try
        {
            Guid? requested = null;
            editor.EditSourceRequested += id => requested = id;
            editor.AddNode("Code");
            var card = Assert.Single(editor.Canvas.Scene.Cards);
            var center = At(editor, window, card.Bounds.Center);
            for (var index = 0; index < 2; index++)
            {
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
            }
            Assert.Equal(Assert.Single(editor.SelectedIds), requested);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void DuplicateCopiesInternalConnectionsAndKeepsInstancesIndependent()
    {
        var graph = NodeCatalog.Default();
        GraphEditorViewModel editor = new();
        editor.SetGraph(graph);
        editor.Select([graph.Nodes[0].Id, graph.Nodes[1].Id]);
        editor.Duplicate();
        Assert.Equal(graph.Nodes.Length + 2, editor.Graph.Nodes.Length);
        Assert.Equal(graph.Connections.Length + 1, editor.Graph.Connections.Length);
        var wire = editor.Graph.Connections[^1];
        Assert.Contains(wire.From, editor.Selected);
        Assert.Contains(wire.To, editor.Selected);
        Assert.NotSame(graph.Nodes[0].Settings, editor.Graph.Nodes[^2].Settings);
        editor.Delete();
        Assert.Equal(graph.Nodes, editor.Graph.Nodes);
        Assert.Equal(graph.Connections, editor.Graph.Connections);
    }

    [AvaloniaFact]
    public void RightClickBrowsesNestedCategoriesAtWorldPointAndSearchFindsOperators()
    {
        Assert.Equal(NodeCatalog.Kinds.Keys.Order(), NodePaletteEntry.Root.Search("").Select(item => item.Kind!).Distinct().Order());
        var root = NodePaletteEntry.ForProject([]);
        Assert.DoesNotContain(root.Search(""), item => item.Kind is "OnBeat" or "VfxBeat" or "ShaderPixel");
        Assert.Equal("Sin", Assert.Single(root.Search("正弦")).Operation);
        Assert.Equal("Beat", Assert.Single(root.Search("节拍")).Kind);
        Assert.Equal("Pulse", Assert.Single(root.Search("脉冲")).Kind);
        Assert.Equal("SpectrumBand", Assert.Single(root.Search("频段取值")).Kind);
        Assert.Equal("Oscillator", Assert.Single(root.Search("振荡")).Kind);
        var (window, editor) = Open(NodeCatalog.Default());
        try
        {
            var canvas = editor.Canvas;
            var expected = new Point(119, 197);
            var location = At(editor, window, expected);
            Drag(window, location, location + new Vector(10, -12), MouseButton.Right);
            Assert.Null(canvas.Palette);
            Assert.Equal(location, At(editor, window, expected));
            window.MouseDown(location, MouseButton.Right);
            window.MouseUp(location, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            var picker = Assert.IsType<NodePalette>(canvas.Palette!.Content);
            NodeGraph? added = null;
            editor.Edited += graph => added = graph;
            foreach (var label in new[] { "逻辑与流程", "条件分支", "图层分支" })
            {
                var row = Assert.Single(picker.GetVisualDescendants().OfType<Button>(),
                    b => b.Tag is NodePaletteEntry item && item.Title == label);
                row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            var node = added!.Nodes[^1];
            Assert.Equal("LayerBranch", node.Kind);
            Assert.Equal(expected.X, node.X, 4);
            Assert.Equal(expected.Y, node.Y, 4);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void UnwiredNumbersEditInPlaceAndRestoreAfterDisconnect()
    {
        var time = NodeCatalog.Create("Time", 0, 0);
        var transform = NodeCatalog.Create("Transform", 230, 0);
        var (window, editor) = Open(new([time, transform], []));
        try
        {
            var canvas = editor.Canvas;
            List<NodeGraph> edits = [];
            editor.Edited += edits.Add;
            NodeField? Field() => canvas.Scene.Cards[1].Fields.SingleOrDefault(field => field.Key == "x");
            var field = At(editor, window, Field()!.Bounds.Center);
            window.MouseDown(field, MouseButton.Left);
            window.MouseUp(field, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var input = Assert.Single(canvas.GetVisualChildren().OfType<TextBox>());
            input.Text = "-12.375";
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.Equal("-12.375", Assert.Single(edits).Nodes[1].Settings["x"]);
            var source = At(editor, window, canvas.Scene.Socket(time.Id, "seconds", true)!.Position);
            var target = At(editor, window, canvas.Scene.Socket(transform.Id, "x", false)!.Position);
            Drag(window, source, target);
            Assert.Null(Field());
            window.MouseDown(target, MouseButton.Right);
            window.MouseUp(target, MouseButton.Right);
            Assert.Equal("-12.375", Field()!.Text);
            Assert.Equal(3, edits.Count);
            Assert.Null(canvas.Palette);
        }
        finally
        {
            window.Close();
        }
    }

    private static (Window, GraphEditorView) Open(NodeGraph graph)
    {
        GraphEditorView editor = new();
        editor.SetGraph(graph);
        Window window = new() { Width = 820, Height = 300, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        return (window, editor);
    }

    private static SKBitmap Capture(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var memory = new MemoryStream();
        frame.Save(memory, PngBitmapEncoderOptions.Default);
        return SKBitmap.Decode(memory.ToArray());
    }

    private static Point At(GraphEditorView editor, Window window, Point world)
    {
        var canvas = editor.Canvas;
        return canvas.TranslatePoint(canvas.ToScreen(world), window)!.Value;
    }

    private static void Drag(Window window, Point start, Point end, MouseButton button = MouseButton.Left)
    {
        window.MouseDown(start, button);
        window.MouseMove((start + end) / 2);
        window.MouseMove(end);
        window.MouseUp(end, button);
    }
}
