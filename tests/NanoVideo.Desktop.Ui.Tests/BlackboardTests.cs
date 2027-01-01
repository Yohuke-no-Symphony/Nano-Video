using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class BlackboardTests
{
    [AvaloniaFact]
    public void EditsReordersAndDragsGraphInputsIntoTheCanvas()
    {
        var root = Directory.CreateTempSubdirectory("nv-blackboard-");
        var document = GeneratorFixture.Attach(new("黑板", 320, 180, new(24)), NodeCatalog.Default());
        var file = ProjectCreationService.Create(root.FullName, document);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(file);
            window.Show();
            studio.OpenGraphFile(studio.Document.Graphs.Single().Id);
            var editor = Assert.IsType<GraphEditorView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Graph).Body.Content);
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var capture = window.CaptureRenderedFrame();
            }
            T Field<T>(string name, int index = 0) where T : Control =>
                editor.GetVisualDescendants().OfType<T>().Where(item => item.Name == name)
                    .OrderBy(item => item.TranslatePoint(default, window)!.Value.Y).ElementAt(index);
            void Click(string name, int index = 0)
            {
                Field<Button>(name, index).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render();
            }
            void Edit(string name, string value, Key key = Key.Enter)
            {
                var box = Field<TextBox>(name);
                box.Text = value;
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
                Render();
            }
            void Drag(Control target)
            {
                var handle = Field<Border>("BlackboardDrag");
                var start = handle.TranslatePoint(new Rect(handle.Bounds.Size).Center, window)!.Value;
                var end = target.TranslatePoint(new Rect(target.Bounds.Size).Center, window)!.Value;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end);
                window.MouseUp(end, MouseButton.Left);
                Render();
            }
            VisualNode[] Inputs() => GraphBlackboard.Inputs(studio.CurrentGraph).ToArray();

            Render();
            Field<ToggleButton>("BlackboardToggle").IsChecked = true;
            Render();
            Click("BlackboardAdd");
            var first = Assert.Single(Inputs()).Id;
            Edit("BlackboardName", "亮度");
            Edit("BlackboardNumber", "0.125");
            Edit("BlackboardNumber", "NaN");
            Assert.Equal(.125, Inputs()[0].Ports[0].DefaultValue);
            Edit("BlackboardNumber", "3", Key.Escape);
            Assert.Equal("0.125", Field<TextBox>("BlackboardNumber").Text);
            Click("BlackboardAdd");
            var second = Inputs()[1].Id;
            Field<ComboBox>("BlackboardType", 1).SelectedItem = "Audio";
            Render();
            Assert.Equal("Audio", Inputs()[1].Ports[0].Type);
            Drag(Field<Border>("BlackboardDrag", 1));
            Assert.Equal([second, first], Inputs().Select(input => input.Id));
            Drag(editor.Canvas);
            Assert.Contains(studio.CurrentGraph.Nodes, item => item.BlackboardInputId == second);
            Click("BlackboardRead", 1);
            Assert.Contains(studio.CurrentGraph.Nodes, item => item.BlackboardInputId == first && item.Label == "亮度");
            Click("BlackboardRemove");
            Assert.Equal(first, Assert.Single(Inputs()).Id);
            Assert.DoesNotContain(studio.CurrentGraph.Nodes, item => item.BlackboardInputId == second);
            window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Render();
            Assert.Equal([second, first], Inputs().Select(input => input.Id));
            Assert.Contains(studio.CurrentGraph.Nodes, item => item.BlackboardInputId == second);
            ProjectStore.Save(studio.File!);
            var saved = ProjectStore.Open(file.Path).Document.Graphs.Single().Graph;
            Assert.Equal([second, first], GraphBlackboard.Inputs(saved).Select(item => item.Id));
            Assert.Equal(.125, saved.Nodes.Single(item => item.Id == first).Ports.Single().DefaultValue);
            Assert.Contains(saved.Nodes, item => item.BlackboardInputId == first);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }

    [Fact]
    public void PastingInputAndReaderRetargetsOnlyTheCopiedReader()
    {
        var input = Subgraphs.Port(true, "速度", "Number", 0, 0, 1);
        var reader = GraphBlackboard.Read(input, 200, 0);
        var editor = new GraphEditorViewModel();
        editor.SetGraph(new([input, reader], []));
        editor.Select([input.Id, reader.Id]);
        editor.Duplicate();
        var copy = Assert.Single(GraphBlackboard.Inputs(editor.Graph), node => node.Id != input.Id);
        Assert.Single(editor.Graph.Nodes, item => item.BlackboardInputId == copy.Id);
        editor.Select([copy.Id]);
        editor.Delete();
        Assert.Equal([input, reader], editor.Graph.Nodes);
    }
}
