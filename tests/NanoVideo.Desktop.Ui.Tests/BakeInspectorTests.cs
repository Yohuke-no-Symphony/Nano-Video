using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class BakeInspectorTests
{
    [AvaloniaFact]
    public void MusicPickerRefreshesAfterManagementAndConvertsMillisecondsToSeconds()
    {
        var clock = Guid.NewGuid();
        PropertyDriver? saved = null;
        var dialog = StudioController.DriverDialog("Scale", null, [], 2, next => saved = next, (_, _) =>
            Task.FromResult<DriverSource[]>([new("Kick", 1, null, clock, "Pulse", true)]));
        try
        {
            dialog.Show();
            Press(dialog, "ManageMusic");
            Assert.Equal(1, Field<ComboBox>(dialog, "DriverSource").SelectedIndex);
            dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            Assert.True(Field<DriverValueEditor>(dialog, "DriverAttack").IsEffectivelyVisible);
            VideoTimeDrawer Time(string key) =>
                Assert.Single(Field<DriverValueEditor>(dialog, key).GetVisualDescendants().OfType<VideoTimeDrawer>());
            Time("DriverAttack").Text = "-1ms";
            Press(dialog, "DriverApply");
            Assert.Null(saved);
            Time("DriverAttack").Text = "20ms";
            Time("DriverRelease").Text = "180ms";
            Press(dialog, "DriverApply");
            Assert.NotNull(saved);
            Assert.Equal(clock, saved.ControllerId);
            Assert.Equal("Pulse", saved.Output);
            Assert.Equal(.02, saved.Mapping!.Attack.TotalSeconds);
            Assert.Equal(.18, saved.Mapping.Release.TotalSeconds);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task BakeRangeAndVectorKeyDialogsValidateBoundsAndProtectEndpoints()
    {
        var owner = new Window();
        try
        {
            owner.Show();
            var dialog = StudioController.BakeDialog("Scale", 2, 2, 60);
            var request = dialog.ShowDialog<(double Start, double End, double Rate)?>(owner);
            Field<DriverValueEditor>(dialog, "BakeRange").SetValue(new(1, 3));
            Press(dialog, "BakeApply");
            Assert.False(request.IsCompleted);
            Field<DriverValueEditor>(dialog, "BakeRange").SetValue(new(1, 2));
            Field<DriverValueEditor>(dialog, "BakeFrequency").SetValue(0);
            Press(dialog, "BakeApply");
            Assert.False(request.IsCompleted);
            Field<DriverValueEditor>(dialog, "BakeFrequency").SetValue(4);
            Press(dialog, "BakeApply");
            Assert.Equal((1d, 2d, 4d), await request);

            var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard);
            var target = new PropertyReference(track.Id, "Scale");
            var original = new TimelineSequence { Tracks = [track] };
            var baked = DriverBake.Apply(original, target, 1, 2, 4, t => new(t, -t));
            var edit = StudioController.BakedKeysDialog("Scale", baked, target, 1.5);
            var result = edit.ShowDialog<TimelineSequence?>(owner);
            var keys = Field<ComboBox>(edit, "BakeKeys");
            Assert.Equal(2, keys.SelectedIndex);
            keys.SelectedIndex = 0;
            Assert.False(Field<Button>(edit, "BakeKeyRemove").IsEnabled);
            keys.SelectedIndex = 2;
            Assert.Equal(new PropertyValue(1.5, -1.5), Field<DriverValueEditor>(edit, "BakeKeyValue").Read());
            Field<DriverValueEditor>(edit, "BakeKeyValue").SetValue(new(.4, .75));
            Press(edit, "BakeKeyApply");
            var edited = Assert.IsType<TimelineSequence>(await result);
            Assert.Equal(new PropertyValue(.4, .75), Assert.Single(DriverBake.Get(edited, target)).Evaluate(1.5));
            var remove = StudioController.BakedKeysDialog("Scale", edited, target, 1.5);
            var removed = remove.ShowDialog<TimelineSequence?>(owner);
            Press(remove, "BakeKeyRemove");
            var final = Assert.IsType<TimelineSequence>(await removed);
            Assert.Equal(4, Assert.Single(DriverBake.Get(final, target)).Channels[0].Keys.Length);
            Assert.Equal(5, Assert.Single(DriverBake.Get(baked, target)).Channels[0].Keys.Length);
            Assert.False(DriverBake.CanRestore(DriverBake.Restore(final, target), target));
        }
        finally
        {
            owner.Close();
        }
    }

    private static T Field<T>(Window window, string name) where T : Control
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return window.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
    }

    private static void Press(Window window, string name) => Field<Button>(window, name).Command!.Execute(null);
}
