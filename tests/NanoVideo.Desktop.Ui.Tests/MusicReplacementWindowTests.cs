using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Music;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MusicReplacementWindowTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-replace-");

    [AvaloniaFact]
    public void ASelectedItemInALockedGroupDisablesTheWholeFollowCommand()
    {
        var (file, _, _) = Project(root);
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        var open = file.Document.Sequence.Tracks[1];
        var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Locked = true };
        var locked = open with
        {
            Id = Guid.NewGuid(), ParentId = group.Id, Clips = [open.Clips[0] with { Id = Guid.NewGuid() }]
        };
        var document = file.Document with { Sequence = new() { Tracks = [open, group, locked] } };
        model.Configure(document, 4);
        editor.Show(document);
        var board = new TimelineBoard(editor);
        var row = editor.Rows.First(item => item.Track.Id == open.Id);
        editor.SelectMany([new(open.Id, open.Clips[0].Id), new(locked.Id, locked.Clips[0].Id)], false, false);
        var menu = board.CreateContextMenu(row, open.Clips[0], 0);
        Assert.False(menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("BeatFollowMark"))).IsEnabled);
        editor.ToggleFollow();
        Assert.True(editor.BeatTargets.IsEmpty);
        editor.SelectMany([new(open.Id, open.Clips[0].Id, Property: "Rotation", KeyTime: 2),
            new(locked.Id, locked.Clips[0].Id, Property: "Rotation", KeyTime: 2)], true, false);
        Assert.False(editor.CanToggleFollow);
        editor.ToggleFollow();
        Assert.True(editor.BeatTargets.IsEmpty);
        editor.Select(new(open.Id, open.Clips[0].Id, Property: "Rotation", KeyTime: 2));
        editor.ToggleFollow();
        Assert.Single(editor.BeatTargets.Keys);
    }

    [AvaloniaFact]
    public async Task TargetsArePerTimelineAndOnlyTheExplicitFallbackBypassesAConflict()
    {
        var (file, clip, selection) = Project(root);
        var sequence = file.Document.Sequence;
        var original = sequence.Markers[0];
        var collision = original with { Id = Guid.NewGuid(), Name = "Occupied", Start = 2.5 };
        var document = file.Document with { Sequence = sequence with { Markers = [original, collision] } };
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        model.Configure(document, 4);
        editor.Show(document);
        Assert.True(editor.BeatTargets.IsEmpty);
        editor.Select(new(MarkerId: original.Id));
        editor.ToggleFollow();
        Assert.True(editor.FollowingSelection);
        var picture = sequence.Tracks[1];
        editor.Select(new(picture.Id, picture.Clips[0].Id, Property: "Rotation", KeyTime: 2));
        editor.ToggleFollow();
        editor.Select(new(picture.Id, picture.Clips[0].Id));
        editor.ToggleFollow();
        Assert.Single(editor.BeatTargets.Clips);
        Assert.Single(editor.BeatTargets.Keys);
        Assert.Single(editor.BeatTargets.Chapters);
        editor.ToggleFollow();
        Assert.Empty(editor.BeatTargets.Clips);
        editor.ClearSelection();
        using var replacement = new MusicReplacementViewModel(file with { Document = document },
            clip.Id, selection, editor.BeatTargets);
        await replacement.Pending;
        Assert.False(replacement.CanSave);
        Assert.True(replacement.CanReplaceOnly, replacement.Status);
        Assert.Contains(collision.Name, replacement.Status);
        Assert.Null(replacement.Result);
        Assert.Equal(2, replacement.Moves.Length);
        replacement.UseSongOnly();
        Assert.Equal(selection.AssetId, replacement.Result!.Sequence.Tracks[0].Clips[0].AssetId);
        Assert.Same(document.Sequence.Markers, replacement.Result.Sequence.Markers);
        Assert.Same(picture, replacement.Result.Sequence.Tracks[1]);
        using var approved = new MusicReplacementViewModel(file, clip.Id, selection, editor.BeatTargets);
        await approved.Pending;
        Assert.True(approved.CanSave, approved.Status);
        Assert.Equal(2.5, approved.Result!.Sequence.Markers[0].Start.TotalSeconds);
        Assert.Equal(2.5, approved.Result.Sequence.Tracks[1].Clips[0].Curves[0].Keys[1].Time.TotalSeconds);
        editor.Show(document with { TimelineId = Guid.NewGuid() });
        Assert.True(editor.BeatTargets.IsEmpty);
    }

    [AvaloniaTheory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public async Task WindowRejectsShortSelectionsSwitchesSourcesAndClosesWithoutEditing(string language)
    {
        var previous = UiLanguage.Current;
        UiLanguage.Use(language, initialize: true);
        var (file, clip, selection) = Project(root);
        using var model = new MusicReplacementViewModel(file, clip.Id, selection);
        var window = new MusicReplacementWindow(model);
        try
        {
            window.Show();
            await model.Pending;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var sources = window.FindControl<ComboBox>("Sources")!;
            var accept = window.FindControl<Button>("Accept")!;
            Assert.False(string.IsNullOrEmpty(window.Title));
            Assert.True(sources.Bounds.Width > 200);
            Assert.True(accept.IsEnabled, model.Status);
            Assert.Equal(1, model.Result!.Sequence.Tracks[0].Clips[0].SourceIn);
            Assert.Equal(selection.AssetId, model.Result.Sequence.Tracks[0].Clips[0].AssetId);
            sources.SelectedIndex = 1;
            await model.Pending;
            Dispatcher.UIThread.RunJobs();
            Assert.Null(model.Result);
            Assert.Contains("2", model.Status);
            Assert.False(accept.IsEnabled);
            sources.SelectedIndex = 2;
            sources.SelectedIndex = 0;
            await model.Pending;
            Dispatcher.UIThread.RunJobs();
            Assert.True(accept.IsEnabled, model.Status);
            Assert.Same(selection, model.Selected!.Range);
            Assert.Equal(1, model.Result!.Sequence.Tracks[0].Clips[0].SourceIn);
            var item = Assert.Single(model.Toggles);
            Assert.False(item.Follow);
            Assert.Equal(clip.AssetId, model.Result.Sequence.Controllers[0].AssetId);
            item.Follow = true;
            Assert.Equal(file.Document.Sequence.Tracks[0].Id, model.Result.Sequence.Controllers[0].TrackId);
        }
        finally
        {
            window.Close();
            UiLanguage.Use(previous, initialize: true);
        }
        Assert.False(model.CanSave);
        Assert.Same(clip, file.Document.Sequence.Tracks[0].Clips[0]);
    }

    internal static (ProjectFile File, Clip Clip, SourceSelection Range) Project(DirectoryInfo root)
    {
        var old = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/原曲.wav");
        var next = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, Path.Combine(root.FullName, "新曲.wav"));
        SourceTestAudio.Write(next.Path, 8 * AudioMix.SAMPLE_RATE, _ => (0, 0));
        var original = new MusicController(Guid.NewGuid(), "配乐") { Beats = BeatMap.Manual(120, 0, 8), AssetId = old.Id };
        var replacement = new MusicController(Guid.NewGuid(), "校正") { Beats = BeatMap.Manual(96, 0, 8), AssetId = next.Id };
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace)
        {
            ControllerId = original.Id, Output = nameof(MusicOutput.Rms)
        };
        var clip = new Clip(Guid.NewGuid(), "配乐", ClipKind.Audio, 0, 4) { AssetId = old.Id };
        var picture = new Clip(Guid.NewGuid(), "标题", ClipKind.Shape, 0, 4)
        {
            Shape = new(),
            Drivers = new() { ["Opacity"] = [driver] },
            Curves = [new("Rotation", [new(0, 0), new(2, 10)])]
        };
        var document = ProjectDocument.CreateDefault("换曲") with
        {
            Assets = [old, next],
            Subclips = [new(Guid.NewGuid(), "短选段", new(next.Id, 1, 3))],
            Sequence = new()
            {
                Controllers = [original, replacement],
                Markers = [new(Guid.NewGuid(), "入场", 2, MarkerKind.Chapter)],
                Tracks = [new(Guid.NewGuid(), "配乐", TrackKind.Standard) { Clips = [clip] },
                    new(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [picture] }]
            }
        };
        return (FixtureMedia.Stage(new(Path.Combine(root.FullName, "test.nvproj"), document)), clip, new(next.Id, 1, 5));
    }

    public void Dispose() => root.Delete(true);
}
