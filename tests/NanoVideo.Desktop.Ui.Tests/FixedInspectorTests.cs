using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class FixedInspectorTests
{
    [AvaloniaFact]
    public void NodeRowsHaveAccessibleNamesBeforeTheInspectorIsDocked()
    {
        var draft = new NodeInspectorDraft(NodeCatalog.Create("Backdrop", 0, 0), []);
        foreach (var (field, key) in new[] { ("Gain", "GraphGain"), ("Color", "GraphColor"), ("Secondary", "GraphSecondaryColor") })
        {
            var row = WorkbenchTemplates.NodeField(draft, field);
            var text = Assert.IsType<TextBox>(row.Editor);
            Assert.Equal(UiLanguage.Get(key), row.Title);
            Assert.Equal(row.Title, AutomationProperties.GetName(text));
        }
    }

    [AvaloniaFact]
    public async Task ClipAndTrackDraftsRefreshWithSelectionAndTitleBarHistory()
    {
        var first = new Clip(Guid.NewGuid(), "First", ClipKind.Shape, 0, 2) { Shape = new() };
        var second = first with { Id = Guid.NewGuid(), Name = "Second", Start = 3 };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [first, second] };
        await using var app = new McpStudioFixture(new ProjectDocument("Fixed forms", 240, 120, new(24))
        {
            Sequence = new() { Tracks = [track] }
        });
        var window = app.Studio.Window;
        var panels = window.Workbench.Tools.ToDictionary(item => item.Panel, item => item.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline]);
        var inspector = Assert.IsType<ScrollViewer>(panels[WorkbenchPanel.Properties]);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        window.ShowPanel(WorkbenchPanel.Properties);

        InspectorRow Row(string title)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return inspector.GetVisualDescendants().OfType<InspectorRow>().First(row => row.Title == UiLanguage.Get(title));
        }
        InspectorEntry Entry(string key) => Assert.IsType<InspectorEntry>(Row(key).Editor);

        var buttons = window.QuickActions.Children.Cast<Button>().ToArray();
        var ids = new[] { "Save", "Undo", "Redo", "Export" };
        Assert.Equal(ids.Length, buttons.Length);
        for (var i = 0; i < buttons.Length; i++)
        {
            var item = window.Commands.Single(c => c.Id == ids[i]);
            Assert.Same(item.Command, buttons[i].Command);
            Assert.Contains(UiLanguage.Get(item.Id).TrimEnd('…'), AutomationProperties.GetName(buttons[i])!);
            Assert.NotNull(ToolTip.GetTip(buttons[i]));
        }
        editor.Select(new(track.Id, first.Id));
        var name = Entry("SequenceName");
        name.Input.Focus();
        name.Input.Text = "Cancel";
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal(first.Name, name.Input.Text);
        name.Input.Text = "Revised";
        Assert.True(name.Children.OfType<Button>().Single().IsVisible);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Revised", editor.Sequence.Tracks[0].Clips[0].Name);
        Assert.Equal("Revised", Entry("SequenceName").Input.Text);
        Assert.Contains(UiLanguage.Get("Panel.Timeline"), ToolTip.GetTip(buttons[1])!.ToString()!);
        await Quick(app, 1);
        Assert.Equal(first.Name, Entry("SequenceName").Input.Text);
        await Quick(app, 2);
        Assert.Equal("Revised", Entry("SequenceName").Input.Text);
        editor.Select(new(track.Id, second.Id));
        Assert.Equal(second.Name, Entry("SequenceName").Input.Text);
        var row = Row("SequenceDuration");
        var drag = Assert.Single(row.GetVisualDescendants().OfType<NumericDragLabel>());
        Assert.Same(Entry("SequenceDuration").Input, drag.Input);
        ProjectDocument? preview = null;
        editor.PreviewRequested += document => preview = document;
        var p = drag.TranslatePoint(new Point(4, 4), window)!.Value;
        window.MouseDown(p, MouseButton.Left);
        window.MouseMove(p.WithX(p.X + 40));
        Assert.Equal(2.4, preview!.Sequence.Tracks[0].Clips[1].Duration, 6);
        Assert.Equal(2, editor.Sequence.Tracks[0].Clips[1].Duration);
        window.MouseUp(p.WithX(p.X + 40), MouseButton.Left);
        Assert.Equal(2.4, editor.Sequence.Tracks[0].Clips[1].Duration, 6);
        await Quick(app, 1);
        Assert.Equal(2, editor.Sequence.Tracks[0].Clips[1].Duration);
        editor.Select(new(track.Id));
        var muted = Assert.IsType<CheckBox>(Row("SequenceMute").Editor);
        muted.IsChecked = true;
        Assert.True(editor.Sequence.Tracks.Single().Muted);
        await Quick(app, 1);
        Assert.False(Assert.IsType<CheckBox>(Row("SequenceMute").Editor).IsChecked);
    }

    [AvaloniaFact]
    public async Task InputTypeSwitchKeepsIndependentNumberAndVectorDraftsUntilApply()
    {
        var graph = EffectGraphs.Create(GraphKind.Generator, "Editable");
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Port") with { Graphs = [graph] });
        var studio = app.Studio;
        var window = studio.Window;
        studio.OpenGraphFile(graph.Id);
        var panels = window.Workbench.Tools.ToDictionary(item => item.Panel, item => item.Body.Content);
        var editor = Assert.IsType<GraphEditorView>(panels[WorkbenchPanel.Graph]);
        var inspector = Assert.IsType<ScrollViewer>(panels[WorkbenchPanel.Properties]);
        window.ShowPanel(WorkbenchPanel.Properties);
        editor.AddNode("GraphInput");
        var id = Assert.Single(editor.SelectedIds);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var fields = inspector.GetVisualDescendants().OfType<InspectorRow>().ToArray();
        var port = fields.Single(f => f.Title == UiLanguage.Get("GraphPortType"));
        var choices = Assert.IsType<ComboBox>(port.Editor);
        var defaults = fields.Where(f => f.Title == UiLanguage.Get("GraphDefaultNumber")).ToArray();
        var scalar = Assert.IsType<TextBox>(defaults[0].Editor);
        var pair = Assert.IsType<VectorEditor>(defaults[1].Editor);
        var before = studio.Document;
        scalar.Text = "9";
        choices.SelectedItem = "Vector2";
        Assert.False(defaults[0].IsVisible);
        Assert.True(defaults[1].IsVisible);
        Assert.False(pair.XLabel.IsEnabled);
        pair.XLabel.Input.Text = "-";
        pair.YLabel.Input.Text = "5.5";
        choices.SelectedItem = "Number";
        Assert.Equal("9", scalar.Text);
        choices.SelectedItem = "Vector2";
        Assert.Equal("-", pair.XLabel.Input.Text);
        pair.XLabel.Input.Text = "-2.25";
        Assert.Same(before, studio.Document);
        var apply = inspector.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, UiLanguage.Get("Properties")));
        apply.Command!.Execute(null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        NodePort Current() => studio.CurrentGraph.Nodes.Single(n => n.Id == id).Ports.Single();
        Assert.Equal("Vector2", Current().Type);
        Assert.Equal(new Vector2(-2.25, 5.5), Current().VectorDefaultValue);
        await Quick(app, 1);
        Assert.Equal("Number", Current().Type);
        await Quick(app, 2);
        Assert.Equal(new Vector2(-2.25, 5.5), Current().VectorDefaultValue);
    }

    private static async Task Quick(McpStudioFixture app, int index)
    {
        var button = Assert.IsType<Button>(app.Studio.Window.QuickActions.Children[index]);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(button.Command).ExecuteAsync(null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        app.Studio.Window.UpdateLayout();
    }
}
