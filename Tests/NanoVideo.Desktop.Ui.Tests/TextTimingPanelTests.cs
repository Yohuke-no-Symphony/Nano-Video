using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TextTimingPanelTests
{
    [AvaloniaFact]
    public async Task StylesPanelShowsOverlapsLocallyAndPreservesTheOtherEndpointThroughUndo()
    {
        await using var app = new McpStudioFixture();
        var window = app.Studio.Window;
        window.ShowPanel(WorkbenchPanel.Styles);
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Styles]);
        editor.InsertLayer(ClipKind.Text);
        var selection = new TextSelectionModel(editor);
        var start = Math.BitIncrement(1d / 3);
        var end = Math.BitDecrement(5d / 3);
        selection.Edit(layer => layer with
        {
            Content = "á🎵Z", Timing = [new(0, 4, start, end), new(4, 1, 2, 3)]
        });
        TextLayer Read() => selection.Clips.Single().Clip.Text!;
        var original = Read();
        var timing = Select(panel, 0, 4);
        var model = Assert.IsType<TextTimingViewModel>(timing.DataContext);
        timing.CueEnd.Value = 2.5m;
        Press(timing.CueSet);
        Render(panel);
        Assert.Equal(UiLanguage.Get("TextTimingConflict"), model.Error);
        Assert.True(timing.CueError.IsEffectivelyVisible);
        Assert.Equal(model.Error, timing.CueError.Text);
        Assert.Same(original, Read());
        timing.CueEnd.Value = 1.5m;
        Press(timing.CueSet);
        Render(panel);
        Assert.Equal(start, Read().Timing[0].StartSeconds);
        Assert.Equal(1.5, Read().Timing[0].EndSeconds);
        var undo = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command);
        await undo.ExecuteAsync(null);
        Assert.Equal(original.Timing, Read().Timing);
        timing = Select(panel, 0, 4);
        timing.CueStart.Value = .5m;
        Press(timing.CueSet);
        Assert.Equal(.5, Read().Timing[0].StartSeconds);
        Assert.Equal(end, Read().Timing[0].EndSeconds);
    }

    [AvaloniaFact]
    public async Task PrimaryAndPinnedInspectorsShareTimingCommandsAndRespectGraphemeBoundaries()
    {
        await using var app = new McpStudioFixture();
        var window = app.Studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
        var undo = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command);
        editor.InsertLayer(ClipKind.Text);
        var first = editor.Selection.ClipId!.Value;
        editor.ChangeText(first, "á🎵Z");
        TextLayer Read(Guid id) => app.Studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id).Text!;

        var timing = Select(primary, 4, 1);
        Assert.Equal("á🎵", Assert.IsType<TextTimingViewModel>(timing.DataContext).Selected);
        Assert.False(timing.CueClear.IsEffectivelyEnabled);
        timing.CueStart.Value = .125m;
        timing.CueEnd.Value = 1.125m;
        Press(timing.CueSet);
        var initial = Assert.Single(Read(first).Timing);
        Assert.Equal(new TextCue(0, 4, .125, 1.125), initial);
        Render(primary);
        Press(Assert.Single(primary.GetVisualDescendants().OfType<Button>(), item => item.Name == "InspectorPin"));
        var pin = Assert.Single(window.Workbench.Inspectors).Body;
        editor.InsertLayer(ClipKind.Text);
        var second = editor.Selection.ClipId!.Value;
        editor.ChangeText(second, "Other");
        Assert.False(Select(pin, 1, 1).CueSplit.IsEffectivelyEnabled);
        timing = Select(pin, 2, 2);
        Press(timing.CueSplit);
        var split = Read(first).Timing;
        Assert.Equal([new TextCue(0, 2, .125, .625), new TextCue(2, 2, .625, 1.125)], split);
        Assert.Equal(second, editor.Selection.ClipId);
        Assert.Empty(Read(second).Timing);
        timing = Select(pin, 4, 0);
        Press(timing.CueSet);
        Assert.Equal(initial, Assert.Single(Read(first).Timing));
        await undo.ExecuteAsync(null);
        Assert.Equal(split, Read(first).Timing);
        timing = Select(pin, 2, 4);
        Press(timing.CueClear);
        Assert.Equal(split[0], Assert.Single(Read(first).Timing));
        await undo.ExecuteAsync(null);
        Assert.Equal(split, Read(first).Timing);
        Assert.Empty(Read(second).Timing);
    }

    [AvaloniaFact]
    public async Task EditingAcrossCuesReportsRemovedTimingAndUndoRestoresTheOriginalText()
    {
        await using var app = new McpStudioFixture();
        var window = app.Studio.Window;
        window.ShowPanel(WorkbenchPanel.Styles);
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Styles]);
        editor.InsertLayer(ClipKind.Text);
        var selection = new TextSelectionModel(editor);
        selection.Edit(layer => layer with { Content = "ABCD", Timing = [new(0, 2, 0, 1), new(2, 2, 1, 2)] });
        TextLayer Read() => selection.Clips.Single().Clip.Text!;
        var before = Read();
        var timing = Select(panel, 1, 3);
        var field = Assert.Single(panel.GetVisualDescendants().OfType<TextBox>(), box => box.Name == "StyleContent");
        Assert.True(field.IsFocused);
        field.SelectedText = "中";
        timing.CueStart.Focus();
        Render(panel);
        Assert.Equal("A中D", Read().Content);
        Assert.Empty(Read().Timing);
        var warning = Assert.Single(panel.GetVisualDescendants().OfType<TextTimingView>()).CueRemoved;
        Assert.True(warning.IsEffectivelyVisible);
        Assert.Equal(UiLanguage.Get("TextTimingRemoved"), warning.Text);
        var undo = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command);
        await undo.ExecuteAsync(null);
        Render(panel);
        Assert.Equal(before.Content, Read().Content);
        Assert.Equal(before.Timing, Read().Timing);
        Assert.False(Assert.Single(panel.GetVisualDescendants().OfType<TextTimingView>()).CueRemoved.IsEffectivelyVisible);
    }

    private static void Press(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled);
        Assert.True(button.IsEffectivelyVisible);
        button.BringIntoView();
        var window = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(button));
        Render(window);
        using var frame = window.CaptureRenderedFrame();
        var position = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseMove(position);
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static TextTimingView Select(Control panel, int start, int end)
    {
        Render(panel);
        var field = Assert.Single(panel.GetVisualDescendants().OfType<TextBox>(), item => item.Name == "StyleContent");
        Assert.True(field.Focus());
        field.SelectionStart = start;
        field.SelectionEnd = end;
        Render(panel);
        return Assert.Single(panel.GetVisualDescendants().OfType<TextTimingView>());
    }

    private static void Render(Control panel)
    {
        Dispatcher.UIThread.RunJobs();
        TopLevel.GetTopLevel(panel)!.UpdateLayout();
    }
}
