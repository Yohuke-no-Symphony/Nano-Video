using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Workbench;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigStaticActionTests
{
    private readonly Guid bone = Guid.NewGuid();
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid action = Guid.NewGuid();

    private ProjectDocument Project()
    {
        var actor = new RigAsset(rig, 100, 100) { Bones = [new(bone, "Root", default, 10)] };
        var motion = new RigAnimation(action, rig, 0, [new(RigChannels.Rotation(bone), [new(0, 20)])]);
        return ProjectDocument.CreateDefault("Actor") with
        {
            Resources = [new(rig, "Assets/Actor.nvrig", JsonSerializer.Serialize(actor)),
                new(action, "Assets/Rest.nvanim", RigResources.Write(motion))]
        };
    }

    [AvaloniaFact]
    public void StaticActionCanRecordAtZeroAndAnimateOnceItHasDuration()
    {
        var doc = Project();
        var rotation = RigChannels.Rotation(bone);
        using var vm = new RigAnimatorViewModel(doc.Resources[1], () => doc, _ => throw new InvalidOperationException(),
            item => doc = doc with { Resources = [doc.Resources[0], item] }, (_, _) => { });
        var view = new RigActionView { DataContext = vm };
        var window = new Window { Width = 1100, Height = 730, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var play = view.FindControl<Button>("Play")!;
            Assert.False(play.IsEffectivelyEnabled);
            Assert.True(view.FindControl<TimeEditor>("DurationEditor")!.IsEffectivelyEnabled);
            Assert.True(view.FindControl<ToggleButton>("MotionRecord")!.IsEffectivelyEnabled);
            vm.SelectChannel(rotation);
            vm.PreviewTime = 1;
            Assert.Equal(0, vm.PreviewTime);
            vm.Recording = true;
            vm.KeyX = 33;
            Assert.Equal(33, vm.Frame!.Values[rotation].Scalar);
            vm.Undo();
            Assert.Equal(20, vm.Frame!.Values[rotation].Scalar);
            vm.Redo();
            vm.Save();
            Assert.False(vm.Dirty);
            Assert.Equal(33, RigResources.Get<RigPose>(doc, action).Values[rotation].Scalar);
            vm.ActionDuration = 1;
            Assert.True(play.IsEffectivelyEnabled);
            vm.PreviewTime = .5;
            vm.KeyX = 52;
            vm.ActionDuration = 0;
            Assert.Equal(1, vm.Duration);
            Assert.Equal(2, Assert.Single(vm.Draft.Animation!.Curves).Keys.Length);
            vm.Undo();
            vm.ActionDuration = 0;
            Assert.Equal(0, vm.Duration);
            Assert.Equal(0, vm.PreviewTime);
            Assert.False(play.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PoseBindingsProtectSavedAndPendingActionsAcrossTimelines()
    {
        var doc = Project();
        using var vm = new RigAnimatorViewModel(doc.Resources[1], () => doc, _ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(), (_, _) => { });
        var actor = new RigInstance(rig) { PoseId = action };
        var clip = new Clip(Guid.NewGuid(), "Actor", ClipKind.Rig, 0, 1) { Rig = actor };
        var track = new Track(Guid.NewGuid(), "Stage", TrackKind.Standard) { Clips = [clip] };
        doc = doc with { Sequence = new() { Tracks = [track] } };
        vm.Refresh();
        Assert.False(vm.CanChangeDuration);
        vm.ActionDuration = 2;
        Assert.Equal(0, vm.Duration);
        vm.SelectChannel(RigChannels.Rotation(bone));
        vm.KeyX = 42;
        vm.SetKey();
        Assert.True(vm.CanSave);
        doc = doc with { Sequence = new() };
        vm.Refresh();
        vm.ActionDuration = 1;
        Assert.True(vm.CanSave);
        var suspended = new Clip(Guid.NewGuid(), "Hidden", ClipKind.Empty, 0, 1)
        {
            SuspendedRigs = [new(actor, 0, 1, [], [], [])]
        };
        var other = new TimelineDocument(Guid.NewGuid(), "Other", "", 100, 100, doc.FrameRate)
        {
            Sequence = new() { Tracks = [track with { Clips = [suspended] }] }
        };
        doc = doc with { Timelines = [other] };
        vm.Refresh();
        Assert.False(vm.CanSave);
        vm.Undo();
        Assert.True(vm.CanSave);
        Assert.False(vm.CanChangeDuration);
    }

    [AvaloniaFact]
    public void PosePreviewOpensTheActionAndRefreshesWhenItsDurationChanges()
    {
        var doc = Project();
        var source = doc.Resources[1];
        Guid? edited = null;
        using var vm = new RigEditorViewModel(RigResources.Get<RigAsset>(doc, rig), () => [], _ => throw new InvalidOperationException(),
            _ => Task.FromResult(false), id => edited = id);
        vm.PreviewResource(source, RigResources.Read<RigPose>(source), null);
        Assert.False(vm.HasMotion);
        Assert.True(vm.CanEditMotion);
        vm.EditMotionCommand.Execute(null);
        Assert.Equal(action, edited);
        var timed = RigResources.Read<RigAnimation>(source) with { Duration = 1 };
        vm.RefreshPreview(doc with { Resources = [doc.Resources[0], source with { Source = RigResources.Write(timed) }] });
        Assert.True(vm.HasMotion);
        Assert.Equal(1, vm.PreviewDuration);
        vm.PreviewTime = .5;
        vm.RefreshPreview(doc);
        Assert.False(vm.HasMotion);
        Assert.Equal(0, vm.PreviewTime);
        Assert.Equal(20, vm.Frame!.Values[RigChannels.Rotation(bone)].Scalar);
    }
}
