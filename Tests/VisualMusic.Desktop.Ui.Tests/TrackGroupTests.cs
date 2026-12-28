using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Graph;
using VisualMusic.Desktop.NodeEditor;
using VisualMusic.Desktop.Scenes;
using VisualMusic.Desktop.Studio;
using VisualMusic.Desktop.Views;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class TrackGroupTests
{
    [AvaloniaFact]
    public void InspectorAppliesBackdropStyleAndFractionalInputValues()
    {
        var directory = Directory.CreateTempSubdirectory("vm-inspector-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(directory.FullName));
        var file = ProjectCreationService.Create(directory.FullName, ProjectWithEffect("动态背景"));
        studio.Attach(file);
        try
        {
            window.Show();
            studio.OpenGraphFile(file.Document.Graphs.Single().Id);
            var (graph, panel) = Inspect(window);
            graph.AddNode("Backdrop");
            var mode = panel.GetLogicalDescendants().OfType<ComboBox>().Single();
            mode.SelectedItem = mode.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, "Orbit"));
            var values = panel.GetLogicalDescendants().OfType<TextBox>().ToArray();
            values[^2].Text = "0.875";
            values[^1].Text = "-0.25";
            panel.Children.OfType<Button>().Single(b => Equals(b.Content, "应用属性")).Command!.Execute(null);
            var background = studio.Document.Graphs.Single().Graph.Nodes.Single(node => node.Kind == "Backdrop");
            Assert.Equal("Orbit", background.Settings["Mode"]);
            Assert.Equal("0.875", background.Settings["energy"]);
            Assert.Equal("-0.25", background.Settings["motion"]);
            Assert.Equal("-0.25", graph.Canvas.Scene.Cards.Single(card => card.Ids.Contains(background.Id))
                .Fields.Single(field => field.Key == "motion").Text);
            graph.ClearSelection();
            Assert.Empty(panel.GetLogicalDescendants().OfType<TextBox>());
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task InspectorSavesAutomaticScoreAndBoundMidiGroupsIndependently()
    {
        var directory = Directory.CreateTempSubdirectory("vm-groups-");
        var file = ProjectCreationService.Create(directory.FullName, ProjectWithEffect("分组"));
        var score = Path.Combine(directory.FullName, "谱面.json");
        File.WriteAllText(score, """
            {"duration":2,"bpm":120,"beatsPerBar":4,"bars":1,"tracks":[{"name":"圆号","notes":[]}]}
            """);
        var midi = Path.Combine(directory.FullName, "测试.mid");
        File.WriteAllBytes(midi, Convert.FromHexString("4D546864000000060000000101E04D54726B0000000400FF2F00"));
        file = AssetCatalog.Import(AssetCatalog.Import(file, score), midi);
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(directory.FullName));
        studio.Attach(file);
        try
        {
            window.Show();
            studio.OpenGraphFile(file.Document.Graphs.Single().Id);
            Render(window);
            var (graph, panel) = Inspect(window);
            graph.AddNode("Midi");
            await Assign("进行曲分组…", "自动 · 圆号", 3);
            Assert.Equal(new[] { 3 }, studio.Document.Assets[0].MarchGroups);
            Assert.Null(studio.Document.Graphs.Single().Graph.Nodes.Single(node => node.Kind == "Midi").AssetId);
            panel.GetLogicalDescendants().OfType<ComboBox>().Single().SelectedIndex = 2;
            await Assign("组曲分组…", "自动 · 弦乐", 1);
            Assert.Equal(new[] { 3 }, studio.Document.Assets[0].MarchGroups);
            Assert.Empty(studio.Document.Assets[0].SuiteGroups);
            Assert.Empty(studio.Document.Assets[1].MarchGroups);
            Assert.Equal(new[] { 1 }, studio.Document.Assets[1].SuiteGroups);
            Assert.Equal(studio.Document.Assets[1].Id, studio.Document.Graphs.Single().Graph.Nodes.Single(node => node.Kind == "Midi").AssetId);
            Assert.All(file.Document.Assets, asset => Assert.Empty(asset.MarchGroups));

            async Task Assign(string text, string expected, int group)
            {
                var actions = panel.Children.OfType<WrapPanel>().Single();
                actions.Children.OfType<Button>().Single(button => Equals(button.Content, text)).Command!.Execute(null);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                while (!window.OwnedWindows.Any())
                {
                    await Task.Delay(10, timeout.Token);
                }
                var dialog = Assert.IsType<TrackGroupWindow>(Assert.Single(window.OwnedWindows));
                var view = Assert.IsType<TrackGroupView>(dialog.Content);
                Render(dialog);
                var box = Selector(view, "01");
                Assert.Equal(expected, box.SelectedItem);
                box.SelectedIndex = group + 1;
                Click(dialog, view.SaveButton);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void InspectorRejectsNonFinitePropertiesAndSavesDesignUnits()
    {
        var directory = Directory.CreateTempSubdirectory("vm-bars-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(directory.FullName));
        var file = ProjectCreationService.Create(directory.FullName, ProjectWithEffect("参数"));
        studio.Attach(file);
        try
        {
            window.Show();
            studio.OpenGraphFile(file.Document.Graphs.Single().Id);
            var (graph, panel) = Inspect(window);
            graph.AddNode("MarchBars");
            var original = studio.Document;
            var fields = panel.GetLogicalDescendants().OfType<TextBox>().ToArray();
            var apply = panel.Children.OfType<Button>().Single(button => Equals(button.Content, "应用属性")).Command!;
            Assert.Equal(["0.5", "0.5", "300", "0"], fields[3..].Select(box => box.Text));
            fields[1].Text = "1.25";
            fields[2].Text = "#FF011233";
            foreach (var invalid in new[] { "NaN", "Infinity", "1e90", "-20" })
            {
                fields[5].Text = invalid;
                apply.Execute(null);
                Assert.Same(original, studio.Document);
                Assert.Single(window.OwnedWindows).Close(1);
            }
            fields[5].Text = "342.5";
            fields[6].Text = "40";
            apply.Execute(null);
            var node = studio.Document.Graphs.Single().Graph.Nodes.Single(node => node.Kind == "MarchBars");
            Assert.Equal(1.25, node.Gain);
            Assert.Equal(0xFF011233, node.Color);
            Assert.Equal("342.5", node.Settings["Speed"]);
            Assert.Equal("40", node.Settings["SwitchTime"]);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    private static ProjectDocument ProjectWithEffect(string name) => ProjectDocument.CreateDefault(name) with
    {
        Graphs = [EffectGraphs.Create(GraphKind.Generator, name)]
    };

    private static (GraphEditorView Graph, StackPanel Panel) Inspect(MainWindow window)
    {
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var scroll = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
        return (Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]), Assert.IsType<StackPanel>(scroll.Content));
    }

    [AvaloniaFact]
    public async Task ScrollingAndSearchingRetainTrackOrderAndExistingAssignments()
    {
        var tracks = Enumerable.Range(1, 21).Select(number => $"Part {number:D2}").ToArray();
        tracks[20] = "末轨 · Timpani";
        int[] initial = [1, -1, 0];
        Window owner = new();
        owner.Show();
        TrackGroupWindow dialog = new(tracks, ["弦乐", "铜管", "打击乐"], new int[21], initial)
        {
            Width = 420,
            Height = 310
        };
        try
        {
            var task = dialog.ShowDialog<int[]?>(owner);
            var view = Assert.IsType<TrackGroupView>(dialog.Content);
            Render(dialog);
            Assert.Equal("铜管", Selector(view, "01").SelectedItem);
            Assert.Equal("自动 · 弦乐", Selector(view, "02").SelectedItem);
            view.Tracks.ScrollIntoView(20);
            Render(dialog);
            Assert.Equal("自动 · 弦乐", Selector(view, "21").SelectedItem);
            view.SearchBox.Text = " timpani ";
            Render(dialog);
            Assert.Equal(1, view.Tracks.ItemCount);
            Selector(view, "21").SelectedIndex = 3;
            view.SearchBox.Text = "未匹配";
            Render(dialog);
            Assert.Equal(0, view.Tracks.ItemCount);
            view.SearchBox.Text = "21";
            Render(dialog);
            Assert.Equal("打击乐", Selector(view, "21").SelectedItem);
            Click(dialog, view.SaveButton);
            var result = await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.NotNull(result);
            Assert.Equal(21, result.Length);
            Assert.Equal(initial, result[..3]);
            Assert.All(result[3..20], value => Assert.Equal(-1, value));
            Assert.Equal(2, result[20]);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task ResetIncludesFilteredTracksAndCancelPreservesInput()
    {
        int[] initial = [1, 0];
        Window owner = new();
        owner.Show();
        try
        {
            foreach (var save in new[] { false, true })
            {
                TrackGroupWindow dialog = new(["笛", "琴"], ["木管", "弦乐"], [0, 1], initial);
                var task = dialog.ShowDialog<int[]?>(owner);
                var view = Assert.IsType<TrackGroupView>(dialog.Content);
                Render(dialog);
                view.SearchBox.Text = "琴";
                Render(dialog);
                Click(dialog, view.ResetButton);
                Render(dialog);
                Assert.Equal("自动 · 弦乐", Selector(view, "02").SelectedItem);
                Click(dialog, save ? view.SaveButton : view.CancelButton);
                var result = await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                if (save)
                {
                    Assert.Equal(new[] { -1, -1 }, result);
                }
                else
                {
                    Assert.Null(result);
                }
                Assert.Equal(new[] { 1, 0 }, initial);
            }
        }
        finally
        {
            owner.Close();
        }
    }

    [Fact]
    public void InvalidAssignmentsAndMissingDefaultsFallBackToAutomatic()
    {
        TrackGroupViewModel model = new(["", "笛", "琴"], ["木管"], [0, 2], [-9, 1, 0, 0]);
        Assert.Equal("未命名轨道", model.Visible[0].Name);
        Assert.Equal("自动", model.Visible[1].Choices[0]);
        Assert.Equal("自动", model.Visible[2].Choices[0]);
        int[]? saved = null;
        model.CloseRequested += values => saved = values;
        model.SaveCommand.Execute(null);
        Assert.Equal(new[] { -1, -1, 0 }, saved);
    }

    private static ComboBox Selector(TrackGroupView view, string number)
    {
        return view.Tracks.GetVisualDescendants().OfType<ComboBox>()
            .Single(box => box.DataContext is TrackGroupRow row && row.Number == number);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    private static void Click(Window window, Button button)
    {
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }
}
