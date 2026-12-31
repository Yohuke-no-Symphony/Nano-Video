using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Music;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using TabStrip = Avalonia.Controls.Primitives.TabStrip;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ObjectFieldTests
{
    [AvaloniaFact]
    public void DeclaredSourcesKeepEmptyPagesAndFiltersAreScopedToEachPage()
    {
        var asset = new AssetChoice(0, Guid.NewGuid(), "Song", "Assets/Song.wav", "Audio") { Type = "Audio" };
        var clear = new AssetChoice(1, null, "None", "", "Close") { Kind = AssetChoiceKind.Clear };
        var model = new AssetSelectionViewModel([asset, clear], 0, ["Audio", "Track", "Clip"]);
        var window = new AssetSelectionWindow(model);
        try
        {
            window.Show();
            Render(window);
            var tabs = window.FindControl<TabStrip>("SourceTabs")!;
            Assert.True(tabs.IsVisible);
            Assert.All(tabs.Items.OfType<Avalonia.Controls.Primitives.TabStripItem>(), item => Assert.Equal(13, item.FontSize));
            Assert.Equal(0, tabs.SelectedIndex);
            tabs.SelectedIndex = 1;
            Assert.True(model.Empty);
            Assert.False(model.CanChoose);
            var action = Assert.Single(model.Matches);
            Assert.Equal(AssetChoiceKind.Clear, action.Kind);
            model.Selected = action;
            Assert.True(model.CanChoose);
            Assert.False(model.ShowFilters);
            tabs.SelectedIndex = 0;
            Assert.Equal(asset.Id, model.Selected?.Id);
            Assert.False(model.Empty);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TypedSourcesChooseAndDragExactIdsAndPingWithoutSelecting()
    {
        var root = Directory.CreateTempSubdirectory("nv-object-field-");
        try
        {
            var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, Path.Combine(root.FullName, "Song.wav"));
            SourceTestAudio.Write(asset.Path, 48000 * 4, _ => (0, 0));
            var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group);
            var clip = new Clip(Guid.NewGuid(), "Song", ClipKind.Audio, 0, 1)
            {
                AssetId = asset.Id, SourceIn = .25, Speed = 2, SourceDuration = 4
            };
            var other = clip with { Id = Guid.NewGuid(), Start = 2 };
            var track = new Track(Guid.NewGuid(), "Song", TrackKind.Standard) { ParentId = group.Id, Clips = [clip, other] };
            var text = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Lyrics") };
            var script = Script();
            var component = new ScriptComponent(Guid.NewGuid(), script.Id) { Objects = new() { ["sound"] = track.Id } };
            var owner = new Track(Guid.NewGuid(), "Words", TrackKind.Standard) { Clips = [text], Components = [component] };
            await using var app = new McpStudioFixture(new("Song", 320, 180, new(30))
            {
                Assets = [asset], Scripts = [script], Sequence = new() { Tracks = [group, track, owner] }
            });
            var studio = app.Studio;
            var window = studio.Window;
            var playback = Inspect(studio, owner.Id);
            var editor = playback.Editor;
            var board = window.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var selection = editor.Selection;
            var before = studio.Document;
            var playhead = editor.Now;
            var timelineId = before.TimelineId;
            Guid? Current(string key) => studio.Document.Sequence.Tracks.Single(t => t.Id == owner.Id)
                .Components.Single().Objects.GetValueOrDefault(key);
            AssetReferencePicker Field(string name) => Input<AssetReferencePicker>(window, name);
            var sound = Field("sound");
            var (dialog, model) = Open(window, sound);
            Assert.True(model.ShowSources);
            Assert.Equal(1, dialog.FindControl<TabStrip>("SourceTabs")!.SelectedIndex);
            Assert.Equal(track.Id, model.Selected?.Id);
            Assert.True(model.ShowFilters);
            Assert.DoesNotContain(model.Matches, item => item.Id == asset.Id);
            model.Query = "t:clip Group";
            Assert.Equal([clip.Id, other.Id], model.Matches.Select(item => item.Id));
            Assert.NotEqual(model.Matches[0].Detail, model.Matches[1].Detail);
            model.Query = "";
            model.ActiveFilter = model.Filters.Single(item => item.Type == "Clip");
            model.SourceIndex = 0;
            Assert.False(model.ShowFilters);
            Assert.Equal(asset.Id, model.Selected?.Id);
            dialog.Close();
            Render(window);
            Assert.Same(before, studio.Document);
            Assert.Null(studio.HistoryCheckpoint(timelineId, true));

            var (timing, timingModel) = Open(window, Field("timing"));
            Assert.False(timing.FindControl<TabStrip>("SourceTabs")!.IsVisible);
            Assert.Equal([owner.Id, text.Id, null], timingModel.Matches.Select(item => item.Id));
            timing.Close();
            Render(window);
            var drag = new TimelineObjectDrag(editor.ProjectId, before, clip.Id);
            Assert.Equal(DragDropEffects.None, Drop(Field("timing"), drag));
            Assert.Equal(DragDropEffects.None, Drop(Field("asset"), drag));
            Assert.Equal(DragDropEffects.None, Drop(sound, drag with { ProjectId = Guid.NewGuid() }));
            Assert.Equal(DragDropEffects.None, Drop(sound, drag with { Id = text.Id }));
            Assert.Equal(DragDropEffects.Copy, Drop(sound, drag, preview: true));
            Assert.Same(before, studio.Document);
            Assert.Equal(DragDropEffects.Copy, Drop(sound, drag));
            Render(window);
            Assert.Equal(clip.Id, Current("sound"));
            Assert.Equal(selection, editor.Selection);
            Assert.Equal(playhead, editor.Now);
            Assert.Equal(DragDropEffects.None, Drop(Field("sound"), drag with { Id = other.Id }));
            var checkpoint = studio.HistoryCheckpoint(timelineId, true)!;
            studio.RestoreTimelineEdit(timelineId, true, checkpoint.Id);
            Render(window);
            Assert.Equal(track.Id, Current("sound"));
            Assert.Null(studio.HistoryCheckpoint(timelineId, true));

            (dialog, model) = Open(window, Field("sound"));
            Confirm(window, dialog, model.Matches.Single(item => item.Id == clip.Id));
            Assert.Equal(clip.Id, Current("sound"));
            editor.ToggleExpanded(group.Id);
            Assert.True(editor.GroupClosed(group.Id));
            var reference = Field("sound");
            Click(reference, "AssetPreviewField");
            Render(window);
            Assert.False(editor.GroupClosed(group.Id));
            Assert.Equal(clip.Id, board.PingedId);
            Assert.Equal(selection, editor.Selection);
            Assert.Equal(playhead, editor.Now);
            Assert.Same(reference, Field("sound"));
            DoubleClick(window, reference);
            Assert.Equal(new TimelineSelection(track.Id, clip.Id), editor.Selection);
            Assert.Equal(playhead, editor.Now);
            editor.Select(selection);
            Render(window);
            (dialog, model) = Open(window, Field("sound"));
            model.SourceIndex = 0;
            Confirm(window, dialog, model.Matches.Single(item => item.Id == asset.Id));
            Assert.Equal(asset.Id, Current("sound"));
            var current = studio.Document;
            Assert.Equal(DragDropEffects.Copy, Drop(Field("sound"), new(editor.ProjectId, current, track.Id)));
            Render(window);
            Assert.Equal(track.Id, Current("sound"));
            Assert.Equal(selection, editor.Selection);
            Assert.Throws<InvalidOperationException>(() => studio.SetReference(studio.Document, component.Id, "Objects.timing", clip.Id));
            DoubleClick(window, Field("sound"));
            Assert.Equal(new TimelineSelection(track.Id), editor.Selection);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task BoundNumberSwitchesOutputsOfOneControllerAndRestoresManualValueAndCurve()
    {
        var script = Script();
        var source = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/Song.wav");
        var audio = new Clip(Guid.NewGuid(), "Song", ClipKind.Audio, 0, 3) { AssetId = source.Id };
        var track = new Track(Guid.NewGuid(), "Audio", TrackKind.Standard) { Clips = [audio] };
        var clock = new MusicController(Guid.NewGuid(), "晚风 · 原声") { TrackId = track.Id };
        var binding = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace)
        {
            ControllerId = clock.Id, Output = "Rms", Mapping = new() { OutputMax = new(.75) }
        };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Music = new() { ["energy"] = binding }, Parameters = new() { ["energy"] = .25 },
            Curves = [new("energy", [new(0, .5), new(1, .75)])]
        };
        var owner = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Components = [component] };
        await using var app = new McpStudioFixture(new("Meter", 320, 180, new(30))
        {
            Assets = [source], Scripts = [script], Sequence = new() { Tracks = [track, owner], Controllers = [clock] }
        });
        var studio = app.Studio;
        var window = studio.Window;
        var playback = Inspect(studio, owner.Id);
        ScriptComponent Current() => studio.Document.Sequence.Tracks.Single(t => t.Id == owner.Id).Components.Single();
        var field = Input<AssetReferencePicker>(window, "energy");
        var before = studio.Document;
        var previous = Current().Music["energy"];
        Assert.Equal($"{clock.Name} · {UiLanguage.Get("MusicRms")}", field.LabelAt(field.Picker.SelectedIndex));
        Assert.Equal(DragDropEffects.None, Drop(field, new(playback.Editor.ProjectId, before, track.Id)));
        DoubleClick(window, field);
        var manager = Assert.Single(window.OwnedWindows.OfType<MusicEditorWindow>());
        Assert.Equal(clock.Id, Assert.IsType<MusicEditorViewModel>(manager.DataContext).Current?.Id);
        manager.Close(false);
        Render(window);
        var (dialog, model) = Open(window, field);
        Assert.False(model.ShowSources);
        var rms = model.Matches.Single(choice => choice.Output == "Rms");
        var peak = model.Matches.Single(choice => choice.Output == "Peak");
        Assert.Equal(rms.Id, peak.Id);
        Assert.False(rms.SameValue(peak));
        Assert.Equal(rms, model.Selected);
        Confirm(window, dialog, peak);
        Assert.Equal(previous with { Output = "Peak" }, Current().Music["energy"]);
        (dialog, model) = Open(window, Input<AssetReferencePicker>(window, "energy"));
        Confirm(window, dialog, model.Matches.Single(choice => choice.Kind == AssetChoiceKind.Clear));
        Assert.Empty(Current().Music);
        Assert.Equal(.25, Current().Parameters["energy"].Scalar);
        Assert.Equal(.5, Current().Curves.Single().Evaluate(0));
        Assert.Single(Input<Grid>(window, "energy").Children.OfType<TextBox>());
        studio.RestoreTimelineEdit(before.TimelineId, true, studio.HistoryCheckpoint(before.TimelineId, true)!.Id);
        Render(window);
        Assert.Equal("Peak", Current().Music["energy"].Output);
        playback.Editor.Commit(sequence => sequence with { Controllers = [clock with { TrackId = null }] });
        Render(window);
        var missing = Input<AssetReferencePicker>(window, "energy");
        Assert.Equal(UiLanguage.Get("MusicMissing"), missing.LabelAt(missing.Picker.SelectedIndex));
        (dialog, model) = Open(window, missing);
        Assert.False(model.CanChoose);
        Assert.Equal(clock.Id, model.Selected?.Id);
        Assert.Equal("Peak", model.Selected?.Output);
        Confirm(window, dialog, model.Matches.Single(choice => choice.Kind == AssetChoiceKind.Clear));
        Assert.Empty(Current().Music);
    }

    [AvaloniaFact]
    public async Task TimingAndAnchorReferencesPreserveSplitSourcesUntilExplicitReassignment()
    {
        var line = new Clip(Guid.NewGuid(), "Line", ClipKind.Text, 0, 1) { Text = new("A") };
        var second = line with { Id = Guid.NewGuid(), Start = 1, Text = new("B") };
        var lyrics = new Track(Guid.NewGuid(), "Lyrics", TrackKind.Standard) { Clips = [line, second] };
        var document = GeneratorFixture.Attach(new("Timing", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [lyrics] }
        }, NodeCatalog.Default());
        var owner = document.Sequence.Tracks[0];
        var layer = owner.Clips[0];
        var generator = layer.Generator! with
        {
            Bindings = new() { ["TextTiming"] = line.Id },
            AdditionalBindings = new() { ["TextTiming"] = [second.Id] }
        };
        owner = owner with { Clips = [layer with { Generator = generator }] };
        await using var app = new McpStudioFixture(document with { Sequence = new() { Tracks = [owner, lyrics] } });
        var studio = app.Studio;
        var window = studio.Window;
        var editor = Inspect(studio, owner.Id).Editor;
        editor.Select(new(owner.Id, layer.Id, generator.Id));
        Render(window);
        EffectInstance Current() => studio.Document.Sequence.Tracks[0].Clips[0].Generator!;
        AssetReferencePicker Field(string key) => window.GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(field => field.Tag is AssetReferenceField reference && reference.Field == "Bindings." + key);
        var timing = Field("TextTiming");
        var (dialog, model) = Open(window, timing);
        Assert.False(model.ShowSources);
        dialog.Close();
        Render(window);
        Assert.Equal([line.Id, second.Id], Current().Sources("TextTiming"));
        Assert.Equal(DragDropEffects.None, Drop(timing, new(editor.ProjectId, studio.Document, layer.Id)));
        (dialog, model) = Open(window, timing);
        Confirm(window, dialog, model.Matches.Single(item => item.IsCurrent));
        Assert.Equal([line.Id, second.Id], Current().Sources("TextTiming"));
        (dialog, model) = Open(window, timing);
        Confirm(window, dialog, model.Matches.Single(item => item.Id == line.Id && !item.IsCurrent));
        Assert.Equal([line.Id], Current().Sources("TextTiming"));
        var timeline = studio.Document.TimelineId;
        studio.RestoreTimelineEdit(timeline, true, studio.HistoryCheckpoint(timeline, true)!.Id);
        Render(window);
        Assert.Equal([line.Id, second.Id], Current().Sources("TextTiming"));
        Assert.Equal(DragDropEffects.Copy, Drop(Field("TextTiming"), new(editor.ProjectId, studio.Document, line.Id)));
        Render(window);
        Assert.Equal([line.Id], Current().Sources("TextTiming"));
        Assert.Equal(DragDropEffects.Copy, Drop(Field("Anchor"), new(editor.ProjectId, studio.Document, lyrics.Id)));
        Assert.Equal(lyrics.Id, Current().Bindings["Anchor"]);
    }

    [AvaloniaFact]
    public void GripsKeepSelectionAndAvoidTrimEdgesAndNarrowClips()
    {
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 2) { Shape = new() };
        var small = clip with { Id = Guid.NewGuid(), Start = 3, Duration = .05 };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip, small] };
        var play = new PlaybackViewModel();
        var document = new ProjectDocument("Grips", 320, 180, new(30)) { Sequence = new() { Tracks = [track] } };
        play.Configure(document, 5);
        play.Editor.Show(document);
        play.Editor.Select(new(track.Id, small.Id));
        var board = new TimelineBoard(play.Editor);
        var window = new Window { Width = 800, Height = 132, Content = board };
        try
        {
            window.Show();
            Render(window);
            var middle = play.Editor.Rows[0].Height / 2;
            double X(double t) => TimelineBoard.HEADER + play.Editor.Range.Pixel(t, board.Bounds.Width - TimelineBoard.HEADER);
            var trackPoint = new Point(TimelineBoard.HEADER - 120, middle);
            var clipPoint = new Point(X(clip.End) - 15, middle);
            Assert.Equal(track.Id, board.ReferenceAt(trackPoint));
            Assert.Equal(clip.Id, board.ReferenceAt(clipPoint));
            Assert.Null(board.ReferenceAt(new(X(clip.End) - 2, middle)));
            Assert.Null(board.ReferenceAt(new(X(small.Start) + 2, middle)));
            foreach (var point in new[] { trackPoint, clipPoint })
            {
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                Assert.Equal(small.Id, play.Editor.Selection.ClipId);
                window.MouseUp(point, MouseButton.Left);
                Assert.Equal(small.Id, play.Editor.Selection.ClipId);
            }
            Assert.Same(document, play.Editor.Document);
        }
        finally
        {
            window.Close();
        }
    }

    private static ScriptAsset Script()
    {
        var id = Guid.NewGuid();
        var source = ScriptLanguage.CreateClass("Component", "Meter", id)
            .Replace("public double Energy { get; set; }", """
                public double Energy { get; set; }
                [Input("sound", "Sound", ObjectKind = ComponentObjectKind.AudioSource)]
                public System.Guid Sound { get; set; }
                [Input("timing", "Timing", ObjectKind = ComponentObjectKind.TextTiming)]
                public System.Guid Timing { get; set; }
                [Input("asset", "Asset", ObjectKind = ComponentObjectKind.Audio)]
                public System.Guid Asset { get; set; }
                """);
        return new(id, "Code", "Meter", source, []) { Path = "Assets/Meter.cs" };
    }

    private static PlaybackViewModel Inspect(StudioController studio, Guid track)
    {
        var window = studio.Window;
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Timeline)
            .Body.Content);
        var playback = Assert.IsType<PlaybackViewModel>(timeline.DataContext);
        window.ShowPanel(WorkbenchPanel.Properties);
        playback.Editor.Select(new(track));
        Render(window);
        return playback;
    }

    private static T Input<T>(Window window, string id) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control =>
            AutomationProperties.GetAutomationId(control) == "ComponentInput-" + id);

    private static DragDropEffects Drop(Control field, TimelineObjectDrag drag, bool preview = false)
    {
        using var data = drag.CreateData();
        var e = new DragEventArgs(preview ? DragDrop.DragOverEvent : DragDrop.DropEvent, data, field, default, KeyModifiers.None);
        field.RaiseEvent(e);
        return e.DragEffects;
    }

    private static void Click(Control field, string name) => field.GetVisualDescendants().OfType<Button>()
        .Single(button => button.Name == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void DoubleClick(Window window, AssetReferencePicker field)
    {
        var button = field.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "AssetPreviewField");
        using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        button.RaiseEvent(new PointerPressedEventArgs(button, mouse, window, point, 0, down, KeyModifiers.None, 2));
        Render(window);
    }

    private static (AssetSelectionWindow, AssetSelectionViewModel) Open(Window window, AssetReferencePicker picker)
    {
        Click(picker, "BrowseAsset");
        Render(window);
        var dialog = Assert.Single(window.OwnedWindows.OfType<AssetSelectionWindow>());
        Render(dialog);
        return (dialog, Assert.IsType<AssetSelectionViewModel>(dialog.DataContext));
    }

    private static void Confirm(Window owner, AssetSelectionWindow dialog, AssetChoice choice)
    {
        Assert.IsType<AssetSelectionViewModel>(dialog.DataContext).Selected = choice;
        dialog.FindControl<Button>("Confirm")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(owner);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
