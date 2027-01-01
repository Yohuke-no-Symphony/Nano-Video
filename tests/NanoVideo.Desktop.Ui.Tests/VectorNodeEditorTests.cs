using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VectorNodeEditorTests
{
    [AvaloniaFact]
    public void CompactAxesPreviewAndCommitOnceAtAnyZoomAndDiscardOnEscape()
    {
        var move = NodeInputs.WithVector(NodeCatalog.Create("Transform", 0, 0), "position", new(1, -3));
        var canvas = Open(new([move], []), out var window, out var editor);
        try
        {
            List<NodeGraph?> drafts = [];
            List<NodeGraph> edits = [];
            var starts = 0;
            editor.Edited += edits.Add;
            editor.NumberDragStarted += () => starts++;
            editor.PreviewRequested += drafts.Add;
            Assert.Null(canvas.Scene.Socket(move.Id, "x", false));
            Point Start() => At(canvas, window, canvas.Scene.Cards.Single().Fields.Single(f => f.Key == "x").LabelBounds.Center);
            var start = Start();
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(10, 0));
            window.MouseMove(start + new Vector(20, 0));
            Assert.Empty(edits);
            Assert.Equal(new Vector2(21, -3), NodeInputs.Vector(drafts[^1]!.Nodes[0], "position"));
            window.MouseUp(start + new Vector(20, 0), MouseButton.Left);
            Assert.Equal(new Vector2(21, -3), NodeInputs.Vector(Assert.Single(edits).Nodes[0], "position"));
            canvas.ZoomAt(new Rect(canvas.Bounds.Size).Center, .75);
            start = Start();
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(10, 0));
            Assert.Equal(new Vector2(31, -3), NodeInputs.Vector(drafts[^1]!.Nodes[0], "position"));
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(start + new Vector(10, 0), MouseButton.Left);
            Assert.Null(drafts[^1]);
            Assert.Single(edits);
            Assert.Equal("21", canvas.Scene.Cards.Single().Fields.Single(f => f.Key == "x").Text);
            drafts.Clear();
            window.MouseDown(start, MouseButton.Left);
            window.MouseUp(start, MouseButton.Left);
            Assert.Null(Assert.Single(drafts));
            Assert.Equal(3, starts);
            Assert.Single(edits);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReturningToPivotOriginOrLosingCaptureKeepsTheDynamicDefault()
    {
        var move = NodeCatalog.Create("Transform", 0, 0);
        var canvas = Open(new([move], []), out var window, out var editor);
        try
        {
            List<NodeGraph?> drafts = [];
            List<NodeGraph> edits = [];
            editor.Edited += edits.Add;
            editor.PreviewRequested += drafts.Add;
            editor.NumberFallback = (_, key) => key == "pivotY" ? 540 : null;
            IPointer? pointer = null;
            canvas.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
            var field = canvas.Scene.Cards.Single().Fields.Single(f => f.Key == "pivotY");
            var start = At(canvas, window, field.LabelBounds.Center);
            var end = start + new Vector(5, 0);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            Assert.Equal("545", drafts[^1]!.Nodes.Single().Settings["pivotY"]);
            window.MouseMove(start);
            Assert.Empty(drafts[^1]!.Nodes.Single().Settings);
            window.MouseUp(start, MouseButton.Left);
            Assert.Null(drafts[^1]);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            Assert.NotNull(drafts[^1]);
            Assert.NotNull(pointer);
            pointer.Capture(null);
            Assert.Null(drafts[^1]);
            window.MouseUp(end, MouseButton.Left);
            Assert.Empty(edits);
            Assert.Empty(canvas.Scene.Cards.Single().Fields.Single(f => f.Key == "pivotY").Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ExpandedInputsAcceptOneAxisAndPreventAConflictingWholeConnection()
    {
        var move = NodeCatalog.Create("Transform", 260, 0);
        var combine = NodeCatalog.Create("CombineVector2", 0, 0);
        var canvas = Open(new([combine, move], []), out var window, out var editor);
        try
        {
            List<NodeGraph> edits = [];
            editor.Edited += edits.Add;
            Point Socket(Guid node, string id, bool output) => At(canvas, window, canvas.Scene.Socket(node, id, output)!.Position);
            void Toggle(Guid node, string id, bool output)
            {
                var point = At(canvas, window, canvas.Scene.Socket(node, id, output)!.Toggle.Center);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
            void Connect(string output, string input)
            {
                window.MouseDown(Socket(combine.Id, output, true), MouseButton.Left);
                var point = Socket(move.Id, input, false);
                window.MouseMove(point);
                window.MouseUp(point, MouseButton.Left);
            }

            Toggle(combine.Id, "value", true);
            Toggle(move.Id, "position", false);
            Assert.Empty(edits);
            Connect("value.X", "x");
            Assert.Single(edits);
            Assert.Equal("x", Assert.Single(edits[0].Connections).Input);
            Assert.DoesNotContain(canvas.Scene.Cards[1].Fields, f => f.Key == "x");
            Assert.Contains(canvas.Scene.Cards[1].Fields, f => f.Key == "y");
            Connect("value", "position");
            Assert.Single(edits);
            var axis = Socket(move.Id, "x", false);
            window.MouseDown(axis, MouseButton.Right);
            window.MouseUp(axis, MouseButton.Right);
            Connect("value", "position");
            Assert.Equal("position", Assert.Single(edits[^1].Connections).Input);
            Assert.DoesNotContain(canvas.Scene.Cards[1].Fields, f => f.Key is "x" or "y");
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
        }
        finally
        {
            window.Close();
        }
    }

    private static Point At(GraphCanvas canvas, Window window, Point world) =>
        canvas.TranslatePoint(canvas.ToScreen(world), window)!.Value;

    private static GraphCanvas Open(NodeGraph graph, out Window window, out GraphEditorView editor)
    {
        editor = new();
        editor.SetGraph(graph);
        window = new() { Width = 860, Height = 480, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        return editor.Canvas;
    }
}
