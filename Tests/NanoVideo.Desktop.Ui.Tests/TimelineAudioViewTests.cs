using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineAudioViewTests
{
    private static Track AudioTrack() => new(Guid.NewGuid(), "音频", TrackKind.Standard)
    {
        Clips = [new(Guid.NewGuid(), "音乐", ClipKind.Audio, 0, 10) { AssetId = Guid.NewGuid() }]
    };

    private static ProjectDocument Project(params Track[] tracks) => ProjectDocument.CreateDefault("时间轴") with
    {
        TimelineId = Guid.NewGuid(),
        Sequence = new() { Tracks = tracks }
    };

    [AvaloniaFact]
    public void TrackMenuChangesOnlyAudioViewAndOffersRetryOnFailure()
    {
        var main = AudioTrack() with { Muted = true, Locked = true };
        var other = AudioTrack();
        var editor = new PlaybackViewModel().Editor;
        var project = Project(main, other);
        editor.Show(project);
        editor.Edited += _ => Assert.Fail("音频视图不应编辑工程。");
        var board = new TimelineBoard(editor);
        var changed = 0;
        editor.AudioViewChanged += () => changed++;
        MenuItem Menu() => board.CreateContextMenu(editor.Rows[0], null, 0).Items.OfType<MenuItem>()
            .Single(i => Equals(i.Header, UiLanguage.Get("TimelineAudioDisplay")));
        void Click(string key) => Menu().Items.OfType<MenuItem>()
            .Single(i => Equals(i.Header, UiLanguage.Get(key))).Command!.Execute(null);

        Assert.Equal(TimelineAudioMode.Waveform, editor.AudioMode(main.Id));
        Assert.False(editor.IsAudioExpanded(main.Id));
        Assert.Equal(46, editor.Rows[0].Height);
        Click("TimelineAudioExpand");
        Assert.Equal(TimelineAudioMode.Split, editor.AudioMode(main.Id));
        Assert.Equal(1, changed);
        foreach (var mode in Enum.GetValues<TimelineAudioMode>())
        {
            Click("TimelineAudio" + mode);
            Assert.Equal(mode, editor.AudioMode(main.Id));
            Assert.True(editor.IsAudioExpanded(main.Id));
            Assert.Equal(TimelineAudioMode.Waveform, editor.AudioMode(other.Id));
            Assert.False(editor.IsExpanded(main.Id));
        }
        var height = editor.ResizeTrack(main.Id, 2);
        Click("TimelineAudioCollapse");
        Assert.Equal(46, editor.Rows[0].Height);
        Assert.Equal(TimelineAudioMode.Waveform, editor.AudioMode(main.Id));
        Click("TimelineAudioExpand");
        Assert.Equal(height, editor.Rows[0].Height);
        Assert.Equal(TimelineAudioMode.Overlay, editor.AudioMode(main.Id));
        Assert.DoesNotContain(Menu().Items.OfType<MenuItem>(), item =>
            Equals(item.Header, UiLanguage.Get("TimelineAudioRetry")));
        Guid? retried = null;
        editor.CanRetryAudio = id => id == main.Id;
        editor.RetryAudio = id => retried = id;
        Click("TimelineAudioRetry");
        Assert.Equal(main.Id, retried);
        Assert.Same(project, editor.Document);
    }

    [AvaloniaFact]
    public void AudioMenuIgnoresMidiDetachedVideosAndOuterCompositions()
    {
        var editor = new PlaybackViewModel().Editor;
        var track = AudioTrack();
        var clip = track.Clips[0];
        var mixed = track with
        {
            Clips =
            [
                clip with { Kind = ClipKind.Video, IncludeAudio = false },
                clip with { Kind = ClipKind.Midi },
                clip with { Kind = ClipKind.Composition }
            ]
        };
        Assert.False(editor.CanShowAudio(mixed));
        Assert.True(editor.CanShowAudio(mixed with { Clips = [.. mixed.Clips, clip] }));
        Assert.False(editor.CanShowAudio(track with { Kind = TrackKind.Group }));
    }

    [AvaloniaFact]
    public void AudioButtonOpensModePickerIndependentlyOfEffectExpansionAndWheelOverBlankSpace()
    {
        var model = new PlaybackViewModel();
        var track = AudioTrack();
        var project = Project(track);
        model.Configure(project, 10);
        model.Editor.Show(project);
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 900, Height = 356, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var blank = board.TranslatePoint(new(300, 90), window)!.Value;
            window.MouseWheel(blank, new(0, 1), RawInputModifiers.Alt);
            Assert.Equal(46, Assert.Single(model.Editor.Rows).Height);
            var button = board.TranslatePoint(new(32, 23), window)!.Value;
            window.MouseMove(button);
            Assert.Equal(UiLanguage.Get("TimelineAudioDisplay"), ToolTip.GetTip(board));
            MenuItem? target = null;
            using var listener = MenuItem.HeaderProperty.Changed.AddClassHandler<MenuItem>((item, _) =>
            {
                if (Equals(item.Header, UiLanguage.Get("TimelineAudioSpectrum")))
                {
                    target = item;
                }
            });
            window.MouseDown(button, MouseButton.Left);
            window.MouseUp(button, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(target);
            var popup = TopLevel.GetTopLevel(target);
            Assert.NotNull(popup);
            var center = target.TranslatePoint(new Rect(target.Bounds.Size).Center, popup)!.Value;
            popup.MouseMove(center);
            popup.MouseDown(center, MouseButton.Left);
            popup.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(TimelineAudioMode.Spectrum, model.Editor.AudioMode(track.Id));
            Assert.False(model.Editor.IsExpanded(track.Id));
            Assert.True(Assert.Single(model.Editor.Rows).Height > 46);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AltWheelAnchorsOneRowAndSkipsGroupsAndPropertyRows()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        var focus = AudioTrack();
        var group = new Track(Guid.NewGuid(), "组", TrackKind.Group);
        var project = Project(group, focus, AudioTrack(), AudioTrack(), AudioTrack(), AudioTrack(), AudioTrack());
        model.Configure(project, 10);
        editor.Show(project);
        editor.SetAudioMode(focus.Id, TimelineAudioMode.Overlay);
        editor.Edited += _ => Assert.Fail("调整高度不应编辑工程。");
        var range = model.Range;
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 960, Height = 365, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            Point At(double y) => board.TranslatePoint(new(310, y), window)!.Value;
            var before = editor.Rows.Select(row => row.Height).ToArray();
            var index = editor.Rows.ToList().FindIndex(row => row.Track.Id == focus.Id);
            Assert.True(index > 1);
            window.MouseWheel(At(10), new(0, 1), RawInputModifiers.Alt);
            window.MouseWheel(At(editor.Rows[1].Top + 8), new(0, 1), RawInputModifiers.Alt);
            window.MouseWheel(At(-10), new(0, 1), RawInputModifiers.Alt);
            Assert.Equal(before, editor.Rows.Select(row => row.Height));
            var original = editor.Rows[index];
            var y = original.Top + original.Height * .4;
            window.MouseWheel(At(y), new(0, 1), RawInputModifiers.Alt);
            var after = editor.Rows[index];
            Assert.True(after.Height > original.Height);
            Assert.Equal(.4, (board.Offset + y - after.Top) / after.Height, 6);
            Assert.Equal(index, editor.RowAt(board.Offset + y));
            Assert.Equal(index + 1, editor.RowAt(after.Top + after.Height));
            Assert.Equal(before[index + 1], editor.Rows[index + 1].Height);
            window.MouseWheel(At(y), new(0, -1), RawInputModifiers.Alt);
            Assert.Equal(original.Height, editor.Rows[index].Height, 6);
            Assert.Equal(range, model.Range);
            Assert.Equal(TimelineAudioMode.Overlay, editor.AudioMode(focus.Id));
            Assert.Equal(default, editor.Selection);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void ViewsFollowSaveAsButRemainLocalToEachProjectTimelineAndTrack()
    {
        var folder = Directory.CreateTempSubdirectory("NanoVideo-views-");
        try
        {
            var directory = folder.FullName;
            var path = Path.Combine(directory, "A", "test.nvproj");
            var copyPath = Path.Combine(directory, "B", "test.nvproj");
            var first = AudioTrack();
            var second = AudioTrack();
            var project = Project(first, second);
            var another = Project(first, second);
            var editor = new PlaybackViewModel().Editor;
            editor.Show(project);
            var height = editor.ResizeTrack(first.Id, 2);
            Assert.Equal(TimelineAudioMode.Waveform, editor.AudioMode(first.Id));
            editor.SetAudioMode(second.Id, TimelineAudioMode.Spectrum);
            editor.SaveAudioViewsAs(directory, path);
            editor.Show(another);
            Assert.Equal(46, editor.Rows[0].Height);
            editor.SetAudioMode(first.Id, TimelineAudioMode.Split);
            editor.SaveAudioViewsAs(directory, copyPath);
            editor.SetAudioMode(first.Id, TimelineAudioMode.Overlay);
            editor.SaveAudioViews();
            var reopened = new PlaybackViewModel().Editor;
            reopened.ConfigureAudioViews(directory, path);
            reopened.Show(project);
            Assert.Equal(height, reopened.Rows[0].Height);
            Assert.Equal(TimelineAudioMode.Spectrum, reopened.AudioMode(second.Id));
            reopened.Show(another);
            Assert.Equal(TimelineAudioMode.Split, reopened.AudioMode(first.Id));
            reopened.ConfigureAudioViews(directory, copyPath);
            Assert.Equal(TimelineAudioMode.Overlay, reopened.AudioMode(first.Id));
            reopened.Show(project);
            Assert.Equal(height, reopened.Rows[0].Height);
            Assert.Equal(TimelineAudioMode.Spectrum, reopened.AudioMode(second.Id));
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(copyPath));
            foreach (var json in Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories))
            {
                File.WriteAllText(json, "{");
            }
            reopened.ConfigureAudioViews(directory, path);
            Assert.Equal(46, reopened.Rows[0].Height);
            Assert.False(reopened.IsAudioExpanded(second.Id));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
