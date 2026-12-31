using NanoVideo.Pipeline;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SubgraphEditorTests
{
    [AvaloniaFact]
    public void GraphLabelsChangeWithoutRewritingTheProjectOrUnappliedNames()
    {
        var language = UiLanguage.Current;
        var energy = NodeCatalog.Create("Energy", 0, 0);
        var background = NodeCatalog.Create("Backdrop", 240, 0);
        var output = NodeCatalog.Create("Output", 480, 0);
        var graph = new NodeGraph([energy, background, output],
            [new(energy.Id, "energy", background.Id, "energy"), new(background.Id, "layer", output.Id, "layer")]);
        var document = GeneratorFixture.Attach(ProjectDocument.CreateDefault("保存"), graph);
        try
        {
            WithStudio(document, (studio, editor) =>
            {
                var saved = studio.Document;
                var project = studio.File!;
                var graphPath = Path.Combine(project.DirectoryPath, saved.Graphs.Single().Path);
                var projectBytes = File.ReadAllBytes(project.Path);
                var graphBytes = File.ReadAllBytes(graphPath);
                var properties = studio.Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties).Body;
                editor.SelectNode(background.Id);
                Render(studio.Window);
                var name = properties.GetVisualDescendants().OfType<TextBox>()
                    .Single(input => AutomationProperties.GetName(input) == UiLanguage.Get("SequenceName"));
                foreach (var pack in UiLanguage.Packs)
                {
                    UiLanguage.Use(pack.LanguageID);
                    Render(studio.Window);
                    var card = Assert.Single(editor.Canvas.Scene.Cards, item => item.Ids.Contains(background.Id));
                    Assert.Equal(pack.Strings["NodeKindBackdrop"], card.Title);
                    Assert.Equal(card.Title, name.Text);
                    var socket = editor.Canvas.Scene.Socket(background.Id, "energy", false)!;
                    Assert.Equal("能量", socket.Port.Name);
                    Assert.Equal(pack.Strings["PortEnergy"], socket.Label);
                    var labels = properties.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToArray();
                    Assert.Contains(pack.Strings["PortMotion"], labels);
                    Assert.Contains(pack.Strings["NodeKindEnergy"], labels);
                    Assert.Contains(UiLanguage.Format("InspectorInput", socket.Label), labels);
                    Assert.Same(saved, studio.Document);
                }
                var apply = properties.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, UiLanguage.Get("Properties")));
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render(studio.Window);
                Assert.Equal(background.Label, studio.CurrentGraph.Nodes.Single(n => n.Id == background.Id).Label);
                var draft = properties.GetVisualDescendants().OfType<TextBox>()
                    .Single(input => AutomationProperties.GetName(input) == UiLanguage.Get("SequenceName"));
                draft.Text = "保存";
                UiLanguage.Use("en-US");
                Render(studio.Window);
                Assert.Contains(draft, properties.GetVisualDescendants());
                Assert.Equal("保存", draft.Text);
                Assert.Equal(projectBytes, File.ReadAllBytes(project.Path));
                Assert.Equal(graphBytes, File.ReadAllBytes(graphPath));
            });
        }
        finally
        {
            UiLanguage.Use(language);
        }
    }

    [AvaloniaFact]
    public void ReadOnlyPresetUsesLocalizedBreadcrumbsAndCardsWithoutChangingTheSource()
    {
        var language = UiLanguage.Current;
        var preset = TransitionPresets.All[0];
        var document = GeneratorFixture.Attach(ProjectDocument.CreateDefault("转场"), NodeCatalog.Default());
        try
        {
            WithStudio(document, (studio, editor) =>
            {
                studio.OpenGraphFile(preset.Id);
                var before = studio.Document;
                foreach (var pack in UiLanguage.Packs)
                {
                    UiLanguage.Use(pack.LanguageID);
                    Render(studio.Window);
                    Assert.False(editor.IsEnabled);
                    var title = pack.Strings["TransitionDissolve"];
                    var breadcrumb = editor.Navigator.GetVisualDescendants().OfType<Button>()
                        .Single(button => button.Tag is Guid[] { Length: 0 });
                    Assert.Equal(title, breadcrumb.Content);
                    var shader = Assert.Single(editor.Canvas.Scene.Cards, card => card.Members[0].Kind == "Shader");
                    Assert.Equal(title, shader.Title);
                    Assert.Equal(pack.Strings["PortMotion"], Assert.Single(shader.Sockets, s => s.Port.Id == "motion").Label);
                    Assert.Equal(preset.Graph.Nodes, studio.CurrentGraph.Nodes);
                    Assert.Same(before, studio.Document);
                }
            });
        }
        finally
        {
            UiLanguage.Use(language);
        }
    }

    [AvaloniaFact]
    public void EffectCardWritesBlackboardValuesAndResetsOnlyTheSelectedInput()
    {
        var raw = NodeCatalog.Default();
        var audio = Subgraphs.Port(true, "外部声音", "Audio", 0, 0);
        var speed = Subgraphs.Port(true, "速度", "Number", 0, 120, .25);
        var document = GeneratorFixture.Attach(new("黑板实例", 320, 180, new(24)),
            raw with { Nodes = [audio, speed, .. raw.Nodes] });
        WithStudio(document, (studio, _) =>
        {
            var tools = studio.Window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext).Editor;
            var panel = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var track = editor.Sequence.Tracks[0];
            var audioTrack = editor.Sequence.Tracks[1];
            var clip = Assert.Single(track.Clips);
            var instance = clip.Generator!;
            var speedKey = speed.Id.ToString("N");
            var audioKey = audio.Id.ToString("N");
            EffectInstance Current() => studio.Document.Sequence.Tracks[0].Clips[0].Generator!;
            TextBox Number() => Reset().GetVisualParent()!.GetVisualDescendants().OfType<TextBox>().Single();
            Button Reset() => panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BlackboardReset");
            editor.Select(new(track.Id, clip.Id, instance.Id));
            Render(studio.Window);
            Assert.False(Reset().IsEnabled);
            Assert.Equal(.25, double.Parse(Number().Text!));
            AssetReferencePicker AudioPicker() => panel.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(field => field.Tag is AssetReferenceField reference && reference.Field == $"Bindings.{audioKey}");
            var binding = AudioPicker().Picker;
            Assert.True(binding.TranslatePoint(default, panel)!.Value.Y < Number().TranslatePoint(default, panel)!.Value.Y);
            Assert.Equal(binding.TranslatePoint(default, panel)!.Value.X, Number().TranslatePoint(default, panel)!.Value.X, 1);
            Assert.Throws<InvalidOperationException>(() =>
                studio.SetReference(studio.Document, instance.Id, $"Bindings.{audioKey}", track.Id));
            AudioPicker().GetVisualDescendants().OfType<Button>().Single(button => button.Name == "BrowseAsset")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(studio.Window);
            var dialog = Assert.Single(studio.Window.OwnedWindows.OfType<AssetSelectionWindow>());
            var choices = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
            Assert.True(choices.ShowSources);
            choices.SourceIndex = 1;
            Assert.DoesNotContain(choices.Matches, item => item.Id == track.Id);
            var sound = choices.Matches.Single(item => item.Id == audioTrack.Id);
            choices.Selected = sound;
            dialog.FindControl<Button>("Confirm")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(studio.Window);
            Assert.Equal(audioTrack.Id, Current().Bindings[audioKey]);
            void InputAction(string key)
            {
                var menu = Assert.IsType<ContextMenu>(AudioPicker().ContextMenu);
                menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get(key)))
                    .Command!.Execute(null);
                Render(studio.Window);
            }
            InputAction("EffectInputDisconnect");
            Assert.Equal(Guid.Empty, Current().Bindings[audioKey]);
            Assert.Equal(UiLanguage.Get("SequenceUnbound"), AudioPicker().Picker.SelectedItem);
            InputAction("SequenceDefault");
            Assert.DoesNotContain(audioKey, Current().Bindings);
            AudioPicker().Picker.SelectedIndex = sound.Index;
            Render(studio.Window);
            Assert.Equal(audioTrack.Id, Current().Bindings[audioKey]);
            var field = Number();
            field.Text = "2";
            field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Render(studio.Window);
            Assert.Equal(2, Current().Parameters[speedKey]);
            Assert.Equal(.25, GraphBlackboard.Inputs(studio.CurrentGraph).Last().Ports.Single().DefaultValue);
            Assert.True(Reset().IsEnabled);
            var insert = panel.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Id == instance.Id)
                .GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == UiLanguage.Get("SequenceAddKey"));
            insert.Command!.Execute(null);
            Render(studio.Window);
            Assert.Equal(speedKey, Assert.Single(Current().Curves).Property);
            Assert.True(panel.IsEffectivelyVisible);
            var keySelection = editor.Selection;
            Assert.True(keySelection.KeyTime.HasValue);
            editor.Select(new(track.Id, clip.Id, instance.Id));
            editor.Select(keySelection);
            Render(studio.Window);
            Assert.True(Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]).IsEffectivelyVisible);
            editor.Select(new(track.Id, clip.Id, instance.Id));
            Render(studio.Window);
            Reset().Command!.Execute(null);
            Render(studio.Window);
            Assert.Empty(Current().Curves);
            Assert.Empty(Current().Parameters);
            Assert.Null(editor.Selection.KeyTime);
            Assert.Equal(.25, double.Parse(Number().Text!));
            Assert.Equal(audioTrack.Id, Current().Bindings[audioKey]);
            studio.Window.Commands.Single(c => c.Id == "Undo").Command.Execute(null);
            Render(studio.Window);
            Assert.Single(Current().Curves);
            ProjectStore.Save(studio.File!);
            var saved = ProjectStore.Open(studio.File!.Path).Document.Sequence.Tracks[0].Clips[0].Generator!;
            Assert.Equal(2, saved.Parameters[speedKey]);
            Assert.Equal(audioTrack.Id, saved.Bindings[audioKey]);
        }, (root, project) =>
        {
            var path = Path.Combine(root, "Source.wav");
            SourceTestAudio.Write(path, 48000, _ => (0, 0));
            return SourceTestAudio.CreateProject(root, project, path, 1);
        });
    }

    [AvaloniaFact]
    public void EditingAndReplacingEffectGraphPreservesTheInspectedInstance()
    {
        var document = GeneratorFixture.Attach(new("实例属性", 320, 180, new(24)), NodeCatalog.Default());
        WithStudio(document, (studio, graph) =>
        {
            var tools = studio.Window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var effects = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var track = Assert.Single(editor.Sequence.Tracks);
            var clip = Assert.Single(track.Clips);
            var effect = clip.Generator!;
            var instance = new TimelineSelection(track.Id, clip.Id, effect.Id);
            graph.SelectNode(studio.CurrentGraph.Nodes[0].Id);
            editor.Select(instance);
            Assert.Empty(graph.SelectedIds);
            MenuItem Action(string key)
            {
                var card = effects.GetVisualDescendants().OfType<InspectorCard>().Single(c => c.Id == effect.Id);
                Assert.DoesNotContain(card.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, UiLanguage.Get(key)));
                card.IsExpanded = false;
                var trigger = card.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorCardMenu");
                Assert.True(trigger.IsEffectivelyEnabled && trigger.IsEffectivelyVisible);
                var items = Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>().ToArray();
                Assert.DoesNotContain(items, item => item.Name == "SequenceRemoveEffect");
                return Assert.Single(items, item => item.Name == key);
            }

            Render(studio.Window);
            Assert.True(effects.IsEffectivelyVisible);
            effects.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorPin").Command!.Execute(null);
            effects = Assert.IsType<ScrollViewer>(Assert.Single(studio.Window.Workbench.Inspectors).Body.Content);
            Render(studio.Window);
            graph.SelectNode(studio.CurrentGraph.Nodes[0].Id);
            Render(studio.Window);
            Assert.True(effects.IsEffectivelyVisible);
            Assert.True(Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]).IsEffectivelyVisible);
            Action("SequenceEditEffect").Command!.Execute(null);
            Assert.Equal(instance, editor.Selection);
            Render(studio.Window);
            Action("SequenceDuplicate").Command!.Execute(null);
            Assert.Equal(instance, editor.Selection);
            var copy = editor.Sequence.Tracks.Single().Clips.Single().Generator!;
            Assert.NotEqual(effect.GraphId, copy.GraphId);
            Assert.Equal(editor.Graph(copy.GraphId)!.Graph.Nodes, studio.CurrentGraph.Nodes);
            Render(studio.Window);
            editor.Select(new(track.Id, clip.Id));
            Render(studio.Window);
            Assert.Equal(copy.Id, Assert.Single(effects.GetVisualDescendants().OfType<InspectorCard>(), card => card.Slot == "Effect").Id);
            Assert.Equal(new TimelineSelection(track.Id, clip.Id), editor.Selection);
        });
    }

    [AvaloniaFact]
    public void TreeJumpsBetweenInstancesAndRestoresBreadcrumbSelectionAndViewport()
    {
        var leaf = Subgraphs.Create("叶片");
        var nested = Subgraphs.Instance(leaf, 20, 20);
        GraphAsset branch = new(Guid.NewGuid(), "分支", new([nested], []));
        var first = Subgraphs.Instance(branch, 0, 0);
        var second = Subgraphs.Instance(branch, 300, 0);
        var output = NodeCatalog.Create("Output", 560, 0);
        var document = GeneratorFixture.Attach(ProjectDocument.CreateDefault("父图") with
        {
            Graphs = [leaf, branch]
        }, new([first, second, output], []));
        WithStudio(document, (studio, editor) =>
        {
            editor.Canvas.ZoomAt(new(50, 50), 0.73);
            var initial = editor.Canvas.Viewport;
            studio.EnterSubgraph(first.Id);
            editor.Canvas.ZoomAt(new(30, 30), 0.62);
            var left = editor.Canvas.Viewport;
            studio.EnterSubgraph(nested.Id);
            Render(studio.Window);
            Assert.True(editor.Canvas.EditingChild);
            Assert.Empty(editor.Canvas.Graphs);
            Assert.Throws<InvalidDataException>(() => studio.InsertSubgraph(branch.Id));
            var controls = editor.Navigator.GetVisualDescendants().OfType<Button>();
            controls.Single(item => item.Name == "GraphTreeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(studio.Window);
            var tree = Assert.IsType<Flyout>(editor.Navigator.Tree);
            Assert.True(tree.IsOpen);
            if (Environment.GetEnvironmentVariable("NANOVIDEO_SUBGRAPH_CAPTURE") is { } path)
            {
                using var frame = studio.Window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            var content = Assert.IsType<ScrollViewer>(tree.Content);
            var entries = content.GetVisualDescendants().OfType<Button>().Where(item => item.Tag is Guid[]).ToArray();
            Assert.Contains(entries, item => item.Tag is Guid[] path && path.SequenceEqual([first.Id, nested.Id]));
            var jump = entries.Single(item => item.Tag is Guid[] path && path.SequenceEqual([second.Id]));
            jump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(studio.Window);
            Assert.NotEqual(left, editor.Canvas.Viewport);
            Assert.Empty(editor.SelectedIds);
            studio.EnterSubgraph(nested.Id);
            var root = controls.Single(item => item.Tag is Guid[] { Length: 0 });
            root.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(editor.Canvas.EditingChild);
            Assert.Equal(initial, editor.Canvas.Viewport);
            Assert.Equal(first.Id, Assert.Single(editor.SelectedIds));
            studio.EnterSubgraph(first.Id);
            Assert.Equal(left, editor.Canvas.Viewport);
            Assert.Equal(nested.Id, Assert.Single(editor.SelectedIds));
            studio.EnterSubgraph(nested.Id);
            controls.Single(item => item.Name == "GraphUp").Command!.Execute(null);
            Assert.Equal(left, editor.Canvas.Viewport);
        });
    }

    [AvaloniaFact]
    public void SwitchingTimelinesKeepsDistinctGraphPathsAndSelectionForCopies()
    {
        var child = Subgraphs.Create("透传");
        var node = Subgraphs.Instance(child, 0, 0);
        var document = GeneratorFixture.Attach(ProjectDocument.CreateDefault("完整版") with
        {
            Graphs = [child]
        }, new([node, NodeCatalog.Create("Output", 250, 0)], []));
        WithStudio(document, (studio, editor) =>
        {
            var original = studio.Document.TimelineId;
            studio.EnterSubgraph(node.Id);
            editor.SelectNode(child.Graph.Nodes[0].Id);
            editor.Canvas.ZoomAt(new(40, 50), 0.67);
            var initial = editor.Canvas.Viewport;
            studio.ActivateTimeline(TimelineFiles.Create(studio.Document, "短版", original));
            Assert.False(editor.IsEnabled);
            Assert.Empty(editor.SelectedIds);
            editor.Canvas.ZoomAt(new(70, 20), 0.88);
            studio.ActivateTimeline(TimelineFiles.Select(studio.Document, original));
            Assert.True(editor.Canvas.EditingChild);
            Assert.Equal(initial, editor.Canvas.Viewport);
            Assert.Equal(child.Graph.Nodes[0].Id, Assert.Single(editor.SelectedIds));
        });
    }

    [AvaloniaFact]
    public void EditingPublicPortChangesAllReferencesAndPersistsTheDefinitionSeparately()
    {
        var output = NodeCatalog.Create("Output", 250, 0);
        WithStudio(GeneratorFixture.Attach(ProjectDocument.CreateDefault("图文件"), new([output], [])), (studio, editor) =>
        {
            studio.CreateSubgraph("可复用.nvgraph");
            var asset = Assert.Single(studio.Document.Graphs, g => g.Kind == GraphKind.Subgraph);
            Assert.Equal("可复用", asset.Name);
            studio.OpenGraphFile(studio.Document.Graphs.Single(g => g.Kind == GraphKind.Generator).Id);
            studio.InsertSubgraph(asset.Id);
            studio.InsertSubgraph(asset.Id);
            var instances = studio.CurrentGraph.Nodes.Where(node => node.Kind == "Subgraph").ToArray();
            Assert.Equal(2, instances.Length);
            studio.EnterSubgraph(instances[0].Id);
            editor.AddNode("GraphInput");
            var id = Assert.Single(editor.SelectedIds);
            studio.Window.ShowPanel(WorkbenchPanel.Properties);
            Render(studio.Window);
            var inspector = (Control)studio.Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties).Body.Content!;
            var fields = inspector.GetVisualDescendants().OfType<TextBox>();
            fields.Single(box => AutomationProperties.GetName(box) == "名称").Text = "偏移量";
            fields.Single(box => AutomationProperties.GetName(box) == "默认数值").Text = "12";
            inspector.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, "应用属性")).Command!.Execute(null);
            ProjectStore.Save(studio.File!);
            var reopened = ProjectStore.Open(studio.File!.Path);
            Assert.True(File.Exists(Path.Combine(reopened.DirectoryPath, "Assets", "可复用.nvgraph")));
            Assert.Contains(Assert.Single(reopened.Document.Graphs, g => g.Kind == GraphKind.Subgraph).Graph.Nodes, n => n.Id == id && n.Label == "偏移量");
            var actual = reopened.Document.Graphs.Single(g => g.Kind == GraphKind.Generator).Graph.Nodes.Where(node => node.Kind == "Subgraph").ToArray();
            Assert.Equal(instances.Select(item => item.Id), actual.Select(item => item.Id));
            Assert.All(actual, node =>
            {
                Assert.Equal("偏移量", node.Ports.Single(port => port.Id == id.ToString("N")).Name);
                Assert.Equal(12, NodeInputs.Value(node, id.ToString("N")));
            });
        });
    }

    [AvaloniaFact]
    public void OrdinaryGraphsAreAvailableInTheProjectMenuAndPaletteAndPreserveDropPosition()
    {
        var parent = EffectGraphs.Create(GraphKind.Generator, "Parent");
        var filter = EffectGraphs.Create(GraphKind.Filter, "Filter");
        var property = EffectGraphs.Create(GraphKind.Property, "Scalar");
        var shader = EffectGraphs.Create(GraphKind.Shader, "Raster");
        var project = ProjectDocument.CreateDefault("Graph calls") with { Graphs = [parent, filter, property, shader] };
        WithStudio(project, (studio, editor) =>
        {
            var tree = Assert.IsType<AssetTreeView>(studio.Window.Workbench.Tools.Single(tool =>
                tool.Panel == WorkbenchPanel.Assets).Body.Content);
            var palette = NodePaletteEntry.ForProject([], editor.Canvas.Graphs, true, editor.Canvas.Mode).Search("").ToArray();
            Assert.Contains(palette, item => item.Definition?.Id == filter.Id);
            Assert.Contains(palette, item => item.Definition?.Id == property.Id);
            Assert.DoesNotContain(palette, item => item.Definition?.Id == parent.Id || item.Definition?.Id == shader.Id);
            tree.Model.Selected = tree.Model.Find(filter.Id);
            var menu = tree.CreateContextMenu().Items.OfType<MenuItem>();
            Assert.Contains(menu, item => Equals(item.Header, UiLanguage.Get("ProjectPlace")));
            var add = Assert.Single(menu, item => Equals(item.Header, UiLanguage.Get("AddToGraph")));
            Assert.True(add.IsEnabled);
            add.Command!.Execute(null);
            Render(studio.Window);
            var call = Assert.Single(studio.CurrentGraph.Nodes, node => node.GraphId == filter.Id);
            Assert.Contains(call.Ports, port => !port.IsOutput && port.Type == "Layer");
            studio.InsertSubgraph(property.Id, new(84, 204));
            var placed = Assert.Single(studio.CurrentGraph.Nodes, node => node.GraphId == property.Id);
            Assert.Equal((84d, 204d), (placed.X, placed.Y));
            studio.EnterSubgraph(call.Id);
            Assert.DoesNotContain(editor.Canvas.Graphs, graph => graph.Id == parent.Id || graph.Id == filter.Id);
            Assert.Throws<InvalidDataException>(() => studio.InsertSubgraph(parent.Id));
        });
    }

    [Fact]
    public void PaletteMergesClassMenuPathsAndSkipsPlainClasses()
    {
        ScriptAsset first = new(Guid.NewGuid(), "Code", "类 A", "public class A {}", []) { MenuPath = "工具/信号/增益" };
        var second = first with { Id = Guid.NewGuid(), MenuPath = "工具/信号/衰减" };
        var plain = first with { Id = Guid.NewGuid(), MenuPath = null };
        var root = NodePaletteEntry.ForProject([first, second, plain], [Subgraphs.Create("发光")], child: true);
        var folder = root.Children.Single(item => item.Title == "工具").Children.Single(item => item.Title == "信号");
        Assert.Equal(2, folder.Children.Length);
        Assert.Equal(first.Id, Assert.Single(folder.Search("增益")).Script!.Id);
        Assert.DoesNotContain(root.Search(""), entry => entry.Script?.Id == plain.Id || entry.Kind == "Output");
        Assert.Contains(root.Search(""), entry => entry.Kind == "GraphInput");
        Assert.Equal("发光", Assert.Single(root.Search("发光")).Definition!.Name);
    }

    [AvaloniaFact]
    public void ExtractingAScriptKeepsItsClassAndIdentityWhenReusedInAnotherBranch()
    {
        var input = NodeCatalog.Create("Number", 0, 0);
        var bars = NodeCatalog.Create("Bars", 540, 0);
        var output = NodeCatalog.Create("Output", 800, 0);
        var document = GeneratorFixture.Attach(ProjectDocument.CreateDefault("公共类"),
            new([input, bars, output], [new(bars.Id, "layer", output.Id, "layer")]));
        WithStudio(document, (studio, editor) =>
        {
            editor.AddNode("Code");
            var script = Assert.Single(studio.Document.Scripts);
            Assert.True(ScriptAsset.IsFullSource(script.Source));
            var code = Assert.Single(studio.CurrentGraph.Nodes, item => item.Kind == "Code");
            var graph = studio.CurrentGraph;
            studio.Edit(studio.Document with
            {
                Graphs = [studio.Document.Graphs.Single() with { Graph = graph with
                {
                    Connections = [.. graph.Connections, new(input.Id, "value", code.Id, "energy"),
                        new(code.Id, "value", bars.Id, "energy")]
                } }]
            });
            editor.SelectNode(code.Id);
            studio.ExtractSubgraph("公共计算");
            var asset = Assert.Single(studio.Document.Graphs, g => g.Name == "公共计算");
            Assert.Equal(GraphKind.Generator, asset.Kind);
            Assert.Equal(2, Subgraphs.Ports(asset).Length);
            studio.InsertSubgraph(asset.Id);
            var expanded = Subgraphs.Expand(NodeGraphForExpansion(studio.CurrentGraph), studio.Document.Graphs);
            var copies = expanded.Nodes.Where(node => node.Kind == "Code").ToArray();
            Assert.Equal(2, copies.Length);
            Assert.All(copies, node => Assert.Equal(script.Id, node.ScriptId));
            Assert.Equal(script.Id, Assert.Single(studio.Document.Scripts).Id);
            Assert.Empty(GraphCompiler.Validate(expanded, true));
        });
    }

    private static NodeGraph NodeGraphForExpansion(NodeGraph graph)
    {
        var sink = graph.Nodes.Single(n => n.Kind == "GraphOutput");
        return new(graph.Nodes.Select(n => n == sink ? NodeCatalog.Create("Output", 0, 0) with { Id = n.Id } : n).ToArray(),
            graph.Connections.Select(c => c.To == sink.Id ? c with { Input = "layer" } : c).ToArray());
    }

    [Fact]
    public async Task PipelineRendersBothCopiesWithIndependentOffsets()
    {
        var tile = NodeCatalog.Create("Shader", 0, 0) with
        {
            Source = "float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return p.x < 4 && p.y < 4 ? float4(1, 0, 0, 1) : (float4)0; }"
        };
        var input = Subgraphs.Port(true, "偏移", "Number", 0, 0, 2);
        var move = NodeCatalog.Create("Transform", 0, 0);
        var layer = Subgraphs.Port(false, "图层", "Layer", 0, 0);
        GraphAsset definition = new(Guid.NewGuid(), "方块", new([tile, move, input, layer],
        [
            new(input.Id, "value", move.Id, "x"), new(tile.Id, "layer", move.Id, "input"),
            new(move.Id, "layer", layer.Id, "value")
        ]));
        var a = Subgraphs.Instance(definition, 0, 0);
        var b = NodeInputs.WithValue(Subgraphs.Instance(definition, 0, 0), input.Id.ToString("N"), "16");
        var blend = NodeCatalog.Create("Blend", 0, 0);
        var output = NodeCatalog.Create("Output", 0, 0);
        var doc = GeneratorFixture.Attach(new("双实例", 32, 32, new(60)) { Graphs = [definition] },
            new([a, b, blend, output],
            [
                new(a.Id, layer.Id.ToString("N"), blend.Id, "bottom"),
                new(b.Id, layer.Id.ToString("N"), blend.Id, "top"),
                new(blend.Id, "layer", output.Id, "layer")
            ]));
        var token = TestContext.Current.CancellationToken;
        using var pipeline = await FramePipeline.LoadAsync(new(Path.GetFullPath("graph.nvproj"), doc), token, trusted: true);
        var render = await pipeline.EvaluateAsync(new(0, new(60)), token);
        using var bitmap = new SKBitmap(32, 32);
        using var canvas = new SKCanvas(bitmap);
        render(canvas);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(3, 1));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(17, 1));
        Assert.NotEqual(SKColors.Red, bitmap.GetPixel(10, 1));
    }

    private static void WithStudio(ProjectDocument project, Action<StudioController, GraphEditorView> verify,
        Func<string, ProjectDocument, ProjectFile>? create = null)
    {
        var directory = Directory.CreateTempSubdirectory("vm-graph-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(directory.FullName));
        var file = create?.Invoke(directory.FullName, project) ?? ProjectCreationService.Create(directory.FullName, project);
        try
        {
            studio.Attach(file);
            window.Show();
            studio.OpenGraphFile(studio.Document.Graphs.Single(g => g.Kind == GraphKind.Generator).Id);
            window.ShowPanel(WorkbenchPanel.Graph);
            Render(window);
            verify(studio, Assert.IsType<GraphEditorView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Graph).Body.Content));
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var capture = window.CaptureRenderedFrame();
        Assert.NotNull(capture);
    }
}
