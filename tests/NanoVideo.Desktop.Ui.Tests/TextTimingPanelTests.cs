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
    public void AdjacentEdgesCanRollOrLeaveAGapAndMultiSelectMovesAsOneEdit()
    {
        var playback = new PlaybackViewModel();
        playback.Configure(ProjectDocument.CreateDefault("Timing"), 4);
        playback.SetPosition(1.25);
        var layer = new TextLayer("ABCD")
        {
            Timing = [new(0, 1, 0, 1), new(1, 1, 1, 2), new(2, 1, 2.25, 3), new(3, 1, 3.75, 4)]
        };
        var clip = new Clip(Guid.NewGuid(), "Marks", ClipKind.Text, 0, 4) { Text = layer };
        var edits = new List<TextLayer>();
        var model = new TextTimingViewModel(clip, edit => edits.Add(edit(layer)), playback, new());
        model.SelectCue(0, false);
        model.PreviewDrag(0, TimelineGesture.Right, .24, .02);
        Assert.Equal(1.25, model.Cues[0].EndSeconds.TotalSeconds);
        Assert.Equal(1.25, model.Cues[1].StartSeconds.TotalSeconds);
        model.FinishDrag(false);
        Assert.Empty(edits);
        Assert.Equal(layer.Timing, model.Cues);
        model.Viewport.Link = false;
        model.PreviewDrag(0, TimelineGesture.Right, -.25, .02);
        Assert.Equal(.75, model.Cues[0].EndSeconds.TotalSeconds);
        Assert.Equal(1, model.Cues[1].StartSeconds);
        model.FinishDrag(false);
        model.SelectCue(1, false);
        model.SelectCue(2, true);
        model.PreviewDrag(2, TimelineGesture.Move, .5, .01);
        Assert.Equal("BC", model.Selected);
        Assert.Equal(1.5, model.From.TotalSeconds);
        Assert.Equal(3.5, model.To.TotalSeconds);
        Assert.Equal(.25, (model.Cues[2].StartSeconds - model.Cues[1].EndSeconds).TotalSeconds);
        model.FinishDrag(true);
        var moved = Assert.Single(edits);
        Assert.True(TextTiming.Valid(moved));
        Assert.Equal(1.5, moved.Timing[1].StartSeconds.TotalSeconds);
        Assert.Equal(3.5, moved.Timing[2].EndSeconds.TotalSeconds);
        model.Zoom(2, 1);
        Assert.Equal(.5, model.Viewport.Range.Start.TotalSeconds);
        Assert.Equal(2, model.Viewport.Range.Span);
    }

    [AvaloniaFact]
    public async Task ExpandedEditorSelectsAndDragsFromTheActualLaneAndStaysBoundAfterCommit()
    {
        await using var app = new McpStudioFixture();
        var window = app.Studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
        var playback = Assert.IsType<PlaybackViewModel>(timeline.DataContext);
        playback.Editor.InsertLayer(ClipKind.Text);
        var selection = new TextSelectionModel(playback.Editor);
        selection.Edit(layer => layer with { Content = "AB", Timing = [new(0, 1, 0, 1), new(1, 1, 1, 2)] });
        var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
        var timing = Select(panel, 0, 1);
        Press(timing.CueExpand);
        var dialog = Assert.Single(window.OwnedWindows.OfType<TextTimingEditorWindow>());
        try
        {
            Render(dialog);
            using var frame = dialog.CaptureRenderedFrame();
            var lane = dialog.Editor.CueLane;
            var model = Assert.IsType<TextTimingViewModel>(lane.DataContext);
            var scale = lane.Bounds.Width / model.Viewport.Range.Span;
            var start = lane.TranslatePoint(new Point(scale + 2, lane.Bounds.Height - 15), dialog)!.Value;
            var finish = new Point(start.X + scale * .25, start.Y);
            dialog.MouseMove(start);
            dialog.MouseDown(start, MouseButton.Left);
            dialog.MouseMove(finish);
            dialog.MouseUp(finish, MouseButton.Left);
            Render(dialog);
            var cues = selection.Clips.Single().Clip.Text!.Timing;
            Assert.InRange(cues[0].EndSeconds.TotalSeconds, 1.23, 1.27);
            Assert.Equal(cues[0].EndSeconds, cues[1].StartSeconds);
            Assert.Equal(cues[1].StartSeconds.TotalSeconds, dialog.Editor.CueStart.Value);
            Assert.Equal(1, dialog.Editor.CueContent.SelectionStart);
            Assert.Equal(2, dialog.Editor.CueContent.SelectionEnd);
            model.Zoom(2, 1);
            var range = model.Viewport.Range;
            var from = lane.TranslatePoint(new Rect(lane.Bounds.Size).Center, dialog)!.Value;
            var to = from - new Vector(lane.Bounds.Width / 8, 0);
            dialog.MouseDown(from, MouseButton.Middle);
            dialog.MouseMove(to);
            dialog.MouseUp(to, MouseButton.Middle);
            Assert.Equal(range.Pan(range.Span / 8), model.Viewport.Range);
            Assert.Same(cues, selection.Clips.Single().Clip.Text!.Timing);
        }
        finally
        {
            dialog.Close();
        }
    }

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
        timing.CueEnd.Value = 2.5;
        Press(timing.CueSet);
        Render(panel);
        Assert.Equal(UiLanguage.Get("TextTimingConflict"), model.Error);
        Assert.True(timing.CueError.IsEffectivelyVisible);
        Assert.Equal(model.Error, timing.CueError.Text);
        Assert.Same(original, Read());
        timing.CueEnd.Value = 1.5;
        Press(timing.CueSet);
        Render(panel);
        Assert.Equal(start, Read().Timing[0].StartSeconds.TotalSeconds);
        Assert.Equal(1.5, Read().Timing[0].EndSeconds.TotalSeconds);
        var undo = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command);
        await undo.ExecuteAsync(null);
        Assert.Equal(original.Timing, Read().Timing);
        timing = Select(panel, 0, 4);
        timing.CueStart.Value = .5;
        Press(timing.CueSet);
        Assert.Equal(.5, Read().Timing[0].StartSeconds.TotalSeconds);
        Assert.Equal(end, Read().Timing[0].EndSeconds.TotalSeconds);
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
        timing.CueStart.Value = .125;
        timing.CueEnd.Value = 1.125;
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
