using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Scenes;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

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
            var settings = Assert.Single(panel.GetLogicalDescendants().OfType<TimelineSettingsView>());
            Assert.Equal(settings.GetLogicalDescendants().OfType<TextBox>(),
                panel.GetLogicalDescendants().OfType<TextBox>());
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task EditSchemeUsesBoundInstanceWithoutChangingTheMidiSourceOrNameDraft()
    {
        var root = Directory.CreateTempSubdirectory("nv-groups-");
        var midi = NodeCatalog.Create("Midi", 0, 0);
        var groups = NodeCatalog.Create("NoteGroups", 200, 0);
        var bars = NodeCatalog.Create("GroupedBars", 400, 0);
        var output = NodeCatalog.Create("Output", 600, 0);
        var project = GeneratorFixture.Attach(new("分组", 320, 180, new(24)), new([midi, groups, bars, output],
        [
            new(midi.Id, "notes", groups.Id, "notes"), new(groups.Id, "result", bars.Id, "notes"),
            new(bars.Id, "layer", output.Id, "layer")
        ]));
        var file = ProjectCreationService.Create(root.FullName, project);
        foreach (var name in new[] { "未绑定", "目标" })
        {
            var score = Path.Combine(root.FullName, name + ".nvasset");
            File.WriteAllText(score, $$$"""{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":2,"TrackNames":["{{{name}}}"],"Notes":[],"BarCount":1}}""");
            file = AssetCatalog.Import(file, score);
        }
        var target = file.Document.Assets[1];
        var track = file.Document.Sequence.Tracks[0];
        var clip = track.Clips.Single();
        var first = clip.Generator!.Bind(midi.Id.ToString("N"), target.Id);
        track = track with
        {
            Clips = [clip with { Generator = first }, clip with
            {
                Id = Guid.NewGuid(), Start = 12, Generator = first with { Id = Guid.NewGuid() }
            }]
        };
        file = file with { Document = file.Document with { Sequence = new() { Tracks = [track] } } };
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        studio.Attach(file);
        try
        {
            window.Show();
            studio.OpenGraphFile(first.GraphId);
            var (graph, panel) = Inspect(window);
            graph.SelectNode(midi.Id);
            Assert.DoesNotContain(panel.GetLogicalDescendants().OfType<Button>(), b => b.Name == "EditNoteGroups");
            Assert.Empty(panel.Children.OfType<WrapPanel>());
            graph.SelectNode(groups.Id);
            var nameBox = panel.GetLogicalDescendants().OfType<TextBox>().Single();
            nameBox.Text = "草稿";
            await Edit(panel, "默认方案");
            var node = studio.CurrentGraph.Nodes.Single(n => n.Id == groups.Id);
            Assert.Equal(groups.Label, node.Label);
            Assert.Equal("草稿", nameBox.Text);
            Assert.Null(studio.CurrentGraph.Nodes.Single(n => n.Id == midi.Id).AssetId);
            Assert.Equal(target.Id, Assert.Single(node.GroupScheme!.Assignments).AssetId);
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var playback = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext);
            playback.Editor.Select(new(track.Id, clip.Id, first.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            var effects = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            await Edit(effects, "当前实例");
            var key = groups.Id.ToString("N");
            EffectInstance Instance(int index) => studio.Document.Sequence.Tracks[0].Clips[index].Generator!;
            Assert.Equal("当前实例", Instance(0).GroupOverrides[key].Name);
            Assert.Empty(Instance(1).GroupOverrides);
            Assert.Equal("默认方案", studio.CurrentGraph.Nodes.Single(n => n.Id == groups.Id).GroupScheme!.Name);
            effects.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "ResetNoteGroups").Command!.Execute(null);
            Assert.Empty(Instance(0).GroupOverrides);
            window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Render(window);
            Assert.Equal("当前实例", Instance(0).GroupOverrides[key].Name);

            async Task Edit(Control container, string name)
            {
                container.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "EditNoteGroups").Command!.Execute(null);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var dialog = Assert.IsType<TrackGroupWindow>(Assert.Single(window.OwnedWindows));
                var model = Assert.IsType<TrackGroupViewModel>(dialog.DataContext);
                while (model.Reading)
                {
                    await Task.Delay(10, timeout.Token);
                }
                Assert.Equal("目标", Assert.Single(model.Visible).Name);
                var view = Assert.Single(dialog.GetVisualDescendants().OfType<TrackGroupView>());
                Render(dialog);
                view.SchemeNameBox.Text = name;
                if (model.Groups.Count == 0)
                {
                    Click(dialog, view.AddButton);
                    Render(dialog);
                    view.NameBox.Text = "自定义";
                    Render(dialog);
                    Selector(view, "01").SelectedIndex = 1;
                }
                Click(dialog, view.SaveButton);
                while (dialog.IsVisible)
                {
                    await Task.Delay(10, timeout.Token);
                }
                await Task.Yield();
                Render(window);
            }
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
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
            graph.AddNode("GroupedBars");
            var original = studio.Document;
            var fields = panel.GetLogicalDescendants().OfType<TextBox>().ToArray();
            var apply = panel.Children.OfType<Button>().Single(button => Equals(button.Content, "应用属性")).Command!;
            Assert.Equal(["0.5", "0.5", "300"], fields[3..6].Select(box => box.Text));
            var switchTime = Assert.IsType<VideoTimeDrawer>(fields[6]);
            Assert.Equal("00:00:00.000", switchTime.Text);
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
            switchTime.Text = "-1";
            apply.Execute(null);
            Assert.Same(original, studio.Document);
            Assert.Single(window.OwnedWindows).Close(1);
            switchTime.Text = "00:00:02.750";
            var style = fields.Single(box => box.Name == "NoteStyle");
            style.Text = """{"Bands":0}""";
            apply.Execute(null);
            Assert.Same(original, studio.Document);
            Assert.Single(window.OwnedWindows).Close(1);
            style.Text = """{"Lift":12}""";
            apply.Execute(null);
            var node = studio.Document.Graphs.Single().Graph.Nodes.Single(node => node.Kind == "GroupedBars");
            Assert.Equal(1.25, node.Gain);
            Assert.Equal(0xFF011233, node.Color);
            Assert.Equal("342.5", node.Settings["Speed"]);
            Assert.Equal("2.75", node.Settings["SwitchTime"]);
            Assert.Equal(style.Text, node.Settings["NoteStyle"]);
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
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/parts.mid");
        NoteGroupDefinition one = new(Guid.NewGuid(), "A") { MatchNames = ["Part", "Timpani"] };
        NoteGroupDefinition two = new(Guid.NewGuid(), "B");
        var original = new NoteGroupScheme(Guid.NewGuid(), "方案")
        {
            Groups = [one, two], Assignments = [new(asset.Id, tracks, [two.Id, null, one.Id])]
        };
        var model = new TrackGroupViewModel(original, [asset], (_, _) => Task.FromResult((tracks, Array.Empty<string>())));
        Window owner = new();
        owner.Show();
        var dialog = new TrackGroupWindow(model) { Width = 724, Height = 488 };
        try
        {
            var task = dialog.ShowDialog<NoteGroupScheme?>(owner);
            var view = Assert.Single(dialog.GetVisualDescendants().OfType<TrackGroupView>());
            Render(dialog);
            Assert.Equal("B", Selector(view, "01").SelectedItem);
            Assert.Equal("自动 · A", Selector(view, "02").SelectedItem);
            view.Tracks.ScrollIntoView(20);
            Render(dialog);
            Assert.Equal("自动 · A", Selector(view, "21").SelectedItem);
            view.SearchBox.Text = " timpani ";
            Render(dialog);
            Assert.Equal(1, view.Tracks.ItemCount);
            Selector(view, "21").SelectedIndex = 2;
            view.SearchBox.Text = "未匹配";
            Render(dialog);
            Assert.Equal(0, view.Tracks.ItemCount);
            view.SearchBox.Text = "21";
            Render(dialog);
            Assert.Equal("B", Selector(view, "21").SelectedItem);
            model.DownCommand.Execute(null);
            Render(dialog);
            Assert.Equal("B", Selector(view, "21").SelectedItem);
            Click(dialog, view.SaveButton);
            var result = await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.NotNull(result);
            Assert.Equal(two.Id, result.Groups[0].Id);
            var ids = result.Assignments.Single().GroupIds;
            Assert.Equal(21, ids.Length);
            Assert.Equal(original.Assignments[0].GroupIds, ids[..3]);
            Assert.All(ids[3..20], value => Assert.Null(value));
            Assert.Equal(two.Id, ids[20]);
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
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/a.mid");
        var group = new NoteGroupDefinition(Guid.NewGuid(), "合并") { MatchNames = ["琴"] };
        string[] tracks = ["", "琴"];
        var original = new NoteGroupScheme(Guid.NewGuid(), "方案")
        {
            Groups = [group], Assignments = [new(asset.Id, tracks, [group.Id, group.Id])]
        };
        Window owner = new();
        owner.Show();
        try
        {
            foreach (var save in new[] { false, true })
            {
                var model = new TrackGroupViewModel(original, [asset], (_, _) => Task.FromResult((tracks, Array.Empty<string>())));
                var dialog = new TrackGroupWindow(model);
                var task = dialog.ShowDialog<NoteGroupScheme?>(owner);
                var view = Assert.Single(dialog.GetVisualDescendants().OfType<TrackGroupView>());
                Render(dialog);
                Assert.Equal("未命名轨道", model.Visible[0].Name);
                view.SearchBox.Text = "琴";
                Render(dialog);
                Click(dialog, view.ResetButton);
                Render(dialog);
                Assert.Equal("自动 · 合并", Selector(view, "02").SelectedItem);
                Click(dialog, save ? view.SaveButton : view.CancelButton);
                var result = await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                if (save)
                {
                    Assert.Empty(result!.Assignments);
                }
                else
                {
                    Assert.Null(result);
                }
                Assert.All(original.Assignments[0].GroupIds, id => Assert.Equal(group.Id, id));
            }
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void MultipleSourcesAreExplicitAndRetainIndependentAssignments()
    {
        var first = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/first.mid");
        var second = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/second.mid");
        var model = new TrackGroupViewModel(new(Guid.NewGuid(), "方案"), [first, second], (a, _) => Task.FromResult((new[] { a.Name }, new[] { a.Id.ToString() })));
        Assert.Equal(-1, model.SourceIndex);
        Assert.Empty(model.Visible);
        for (var i = 0; i < 8; i++)
        {
            model.AddCommand.Execute(null);
        }
        model.SelectedGroup!.Name = "自定义";
        model.SelectedGroup.Keywords = "first";
        model.SelectedGroup.Columns = "5";
        model.SelectedGroup.ColorText = "#FFABCD12";
        model.SourceIndex = 1;
        model.Visible[0].SelectedIndex = 8;
        model.SourceIndex = 0;
        Assert.Equal("自动 · 自定义", model.Visible[0].Choices[0]);
        model.Visible[0].SelectedIndex = 3;
        model.SourceIndex = 1;
        Assert.Equal(8, model.Visible[0].SelectedIndex);
        var group = model.SelectedGroup.Id;
        model.UpCommand.Execute(null);
        Assert.Equal(7, model.Visible[0].SelectedIndex);
        model.SelectedGroup = model.Groups[2];
        model.RemoveCommand.Execute(null);
        NoteGroupScheme? saved = null;
        model.CloseRequested += value => saved = value;
        model.SaveCommand.Execute(null);
        Assert.NotNull(saved);
        var assignment = Assert.Single(saved.Assignments);
        Assert.Equal(second.Id, assignment.AssetId);
        Assert.Equal(group, assignment.GroupIds[0]);
        Assert.Equal(0xFFABCD12u, saved.Groups[5].Color);
        Assert.Equal(5, saved.Groups[5].MinimumColumns);
    }

    [AvaloniaFact]
    public void RelinkConflictKeepsOriginalAssignmentUntilTheUserReassigns()
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/score.mid");
        NoteGroupDefinition group = new(Guid.NewGuid(), "A");
        var old = new NoteGroupAssignment(asset.Id, ["A"], [group.Id]) { TrackKeys = ["old"] };
        var original = new NoteGroupScheme(Guid.NewGuid(), "方案") { Groups = [group], Assignments = [old] };
        var model = new TrackGroupViewModel(original, [asset], (_, _) => Task.FromResult((new[] { "A" }, new[] { "new" })));
        Assert.True(model.NeedsReview);
        Assert.Equal(0, model.Visible[0].SelectedIndex);
        model.SchemeName = "新名称";
        NoteGroupScheme? saved = null;
        model.CloseRequested += value => saved = value;
        model.SaveCommand.Execute(null);
        Assert.Equal("old", saved!.Assignments.Single().TrackKeys.Single());
        Assert.Equal(group.Id, saved.Assignments.Single().GroupIds.Single());
        model.Visible[0].SelectedIndex = 1;
        model.SaveCommand.Execute(null);
        Assert.Equal("new", saved.Assignments.Single().TrackKeys.Single());
        Assert.Equal("old", old.TrackKeys.Single());
    }

    [Fact]
    public void OnlyUpstreamBindingsAreEligibleAcrossSubgraphsAndBlackboardReads()
    {
        var unrelated = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/first.mid");
        var target = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/second.mid");
        var input = Subgraphs.Port(true, "Input", "Notes", 0, 0);
        var read = GraphBlackboard.Read(input, 0, 0);
        var group = NodeCatalog.Create("NoteGroups", 0, 0);
        var child = new GraphAsset(Guid.NewGuid(), "Child",
            new([input, read, group], [new(read.Id, "value", group.Id, "notes")]));
        var reference = Subgraphs.Instance(child, 0, 0);
        var midi = NodeCatalog.Create("Midi", 0, 0);
        var root = new GraphAsset(Guid.NewGuid(), "Root",
            new([midi, reference], [new(midi.Id, "notes", reference.Id, input.Id.ToString("N"))]));
        var document = new ProjectDocument("Test", 320, 180, new(24))
        {
            Assets = [unrelated, target], Graphs = [root, child]
        };
        ProjectAsset[] Resolve() => NoteGroupSources.Resolve(document, child, group, null, root, [reference.Id]);
        Assert.Empty(Resolve());
        var music = new Track(Guid.NewGuid(), "M", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "B", ClipKind.Midi, 0, 1) { AssetId = target.Id }]
        };
        var effect = new EffectInstance(Guid.NewGuid(), root.Id).Bind(midi.Id.ToString("N"), music.Id);
        document = document with { Sequence = new() { Tracks = [music with { Effects = [effect] }] } };
        Assert.Equal(target, Assert.Single(Resolve()));
        Assert.Equal(target, Assert.Single(NoteGroupSources.Resolve(document, child, group, effect, root, [reference.Id])));
        var duplicate = reference with { Id = Guid.NewGuid() };
        var both = root with { Graph = root.Graph with { Nodes = [midi, reference, duplicate] } };
        var scopes = GraphReferences.NoteGroups(both, document.Graphs).ToArray();
        Assert.Equal(2, scopes.Length);
        Assert.NotEqual(scopes[0].Id, scopes[1].Id);
        Assert.Empty(NoteGroupSources.Resolve(document, child, group, effect, both, [duplicate.Id]));
        document = document with { Sequence = new()
        {
            Tracks = [music with { Effects = [effect.Bind(midi.Id.ToString("N"), Guid.Empty)] }]
        } };
        Assert.Empty(Resolve());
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
