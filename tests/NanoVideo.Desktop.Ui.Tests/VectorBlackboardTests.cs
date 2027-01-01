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
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VectorBlackboardTests
{
    [AvaloniaFact]
    public void InstanceAxisDragUsesSelectedClipAndResetRestoresGraphDefault()
    {
        var root = Directory.CreateTempSubdirectory("nv-vector-instance-");
        var port = Subgraphs.Port(true, "目标", "Vector2", 0, 0, new Vector2(1, 2));
        var raw = NodeCatalog.Default();
        var project = GeneratorFixture.Attach(new("向量", 320, 180, new(24)), raw with { Nodes = [port, .. raw.Nodes] });
        var track = project.Sequence.Tracks[0];
        var clip = track.Clips[0];
        var key = port.Id.ToString("N");
        EffectInstance Animated(double x, double y) => new(Guid.NewGuid(), clip.Generator!.GraphId)
        {
            Curves = [new(key, [new(0, new Vector2(x, y)), new(3, new Vector2(x + 1, y + 1))])]
        };
        var first = Animated(3, 4);
        var second = Animated(5, 6);
        track = track with
        {
            Clips = [clip with { Generator = first }, clip with { Id = Guid.NewGuid(), Start = 12, Generator = second }]
        };
        project = project with { Sequence = new() { Tracks = [track] } };
        project = EffectInputs.SetVector(project, first.Id, port.Id, new(9, 9));
        var file = ProjectCreationService.Create(root.FullName, project);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(file);
            window.Show();
            studio.OpenGraphFile(first.GraphId);
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var playback = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext);
            var editor = playback.Editor;
            var panel = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            EffectInstance Instance(int index) => studio.Document.Sequence.Tracks[0].Clips[index].Generator!;
            VectorEditor Fields() => panel.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Id == first.Id)
                .GetVisualDescendants().OfType<VectorEditor>().Single();
            Button Reset() => panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BlackboardReset");
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
            }

            editor.Select(new(track.Id, clip.Id, first.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Render();
            playback.SetPosition(1.5);
            Render();
            Assert.Equal("3.5", Fields().XLabel.Input.Text);
            Assert.Equal("4.5", Fields().YLabel.Input.Text);
            playback.SetPosition(0);
            Render();
            var label = Fields().XLabel;
            label.BringIntoView();
            Render();
            Assert.Equal("3", label.Input.Text);
            var start = label.TranslatePoint(new Rect(label.Bounds.Size).Center, window)!.Value;
            var end = start.WithX(start.X + 50);
            Assert.Same(label, window.InputHitTest(start));
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            Assert.Equal("3.5", label.Input.Text);
            Assert.Equal(new Vector2(3, 4), Instance(0).Curves[0].Keys[0].Vector);
            window.MouseUp(end, MouseButton.Left);
            Render();
            Assert.Equal(new Vector2(3.5, 4), Instance(0).Curves[0].Keys[0].Vector);
            Assert.Equal(new Vector2(5, 6), Instance(1).Curves[0].Keys[0].Vector);
            Assert.Equal(new Vector2(9, 9), Instance(0).VectorParameters[key]);
            Assert.True(Reset().IsEnabled);
            Reset().Command!.Execute(null);
            Render();
            Assert.False(Reset().IsEnabled);
            Assert.Empty(Instance(0).VectorParameters);
            Assert.Empty(Instance(0).Curves);
            Assert.Equal("1", Fields().XLabel.Input.Text);
            Assert.Equal("2", Fields().YLabel.Input.Text);
            window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Render();
            Assert.Equal(new Vector2(3.5, 4), Instance(0).Curves[0].Keys[0].Vector);
            Assert.Equal(new Vector2(9, 9), Instance(0).VectorParameters[key]);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void VectorDefaultsKeepBothComponentsAcrossDragRenameUndoAndSave()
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
            VisualNode[] Inputs() => GraphBlackboard.Inputs(studio.CurrentGraph).ToArray();

            Render();
            Field<ToggleButton>("BlackboardToggle").IsChecked = true;
            Render();
            Click("BlackboardAdd");
            var first = Assert.Single(Inputs()).Id;
            Field<ComboBox>("BlackboardType").SelectedItem = "Vector3";
            Render();
            Assert.True(Field<TextBox>("BlackboardZ").IsEffectivelyVisible);
            Edit("BlackboardX", "9");
            Edit("BlackboardY", "-4");
            Edit("BlackboardZ", "7.25");
            Edit("BlackboardName", "方向");
            Edit("BlackboardZ", "1", Key.Escape);
            Assert.True(GraphInputDefaults.TryGet(Inputs()[0], out var triple));
            Assert.Equal(new PropertyValue(9, -4, 7.25), triple);
            Field<ComboBox>("BlackboardType").SelectedItem = "Vector2";
            Render();
            Assert.False(Field<TextBox>("BlackboardZ").IsEffectivelyVisible);
            Vector2? Value() => Inputs()[0].Ports[0].VectorDefaultValue;
            Assert.Equal(new Vector2(), Value());
            Edit("BlackboardY", "12.5");
            Edit("BlackboardX", "3.25");
            Edit("BlackboardName", "位移");
            Edit("BlackboardY", "Infinity");
            Edit("BlackboardY", "5", Key.Escape);
            Assert.Equal(new Vector2(3.25, 12.5), Value());
            Assert.Equal("12.5", Field<TextBox>("BlackboardY").Text);
            var label = editor.Blackboard.GetVisualDescendants().OfType<NumericDragLabel>()
                .Single(l => l.Input == Field<TextBox>("BlackboardX"));
            var start = label.TranslatePoint(new Rect(label.Bounds.Size).Center, window)!.Value;
            var end = start.WithX(start.X + 50);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            Assert.Equal("3.75", label.Input.Text);
            Assert.Equal(new Vector2(3.25, 12.5), Value());
            window.MouseUp(end, MouseButton.Left);
            Render();
            Assert.Equal(new Vector2(3.75, 12.5), Value());
            window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Render();
            Assert.Equal(new Vector2(3.25, 12.5), Value());
            Click("BlackboardRead");
            ProjectStore.Save(studio.File!);
            var saved = ProjectStore.Open(file.Path).Document.Graphs.Single().Graph;
            Assert.Equal(Value(), saved.Nodes.Single(n => n.Id == first).Ports.Single().VectorDefaultValue);
            Assert.Contains(saved.Nodes, n => n.BlackboardInputId == first && n.Ports.Any(p => p.Type == "Vector2"));
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }
}
