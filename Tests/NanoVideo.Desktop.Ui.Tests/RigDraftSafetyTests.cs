using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigDraftSafetyTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-rig-safety-");

    private McpStudioFixture Open(string? extension = null)
    {
        var file = RigEditorFixture.Create(folder.FullName);
        if (extension is not null)
        {
            var rig = RigResources.Read<RigAsset>(file.Document.Resources.Single(r => r.Extension == ".nvrig"));
            var key = RigChannels.Target(rig.Constraints[0].Id);
            var id = Guid.NewGuid();
            var target = new Vector2(190, 110);
            var source = extension == ".nvpose"
                ? JsonSerializer.Serialize(new RigPose(id, rig.Id, new() { [key] = target }))
                : JsonSerializer.Serialize(new RigAnimation(id, rig.Id, 1, [new(key, [new(0, target)])]));
            file = AssetDatabase.SaveResources(file with
            {
                Document = file.Document with
                {
                    Resources = [.. file.Document.Resources, new(id, "Assets/Test" + extension, source)]
                }
            });
        }
        return new(existing: file);
    }

    private static TimelineEditorViewModel Editor(McpStudioFixture app)
    {
        var panel = app.Studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content;
        return ((PlaybackViewModel)((TimelinePanel)panel!).DataContext!).Editor;
    }

    [AvaloniaTheory]
    [InlineData(".nvpose")]
    [InlineData(".nvanim")]
    [InlineData(null)]
    public async Task InspectorRepairsOneMissingResourceWhileTheOtherIsStillMissing(string? extension)
    {
        await using var app = Open(extension);
        var studio = app.Studio;
        var editor = Editor(app);
        var resource = studio.Document.Resources.SingleOrDefault(r => r.Extension == extension);
        editor.InsertRig(studio.Document.Resources.Single(r => r.Extension == ".nvrig"));
        var track = editor.Sequence.Tracks[0];
        var clip = track.Clips[0];
        var missing = clip.Rig! with { PoseId = Guid.NewGuid(), AnimationId = Guid.NewGuid() };
        editor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id, c => c with { Rig = missing }));
        async Task<RigInspectorViewModel> Inspector()
        {
            await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            editor.Select(new(track.Id, clip.Id));
            studio.Window.ShowPanel(WorkbenchPanel.Properties);
            Dispatcher.UIThread.RunJobs();
            studio.Window.UpdateLayout();
            var view = Assert.Single(studio.Window.GetVisualDescendants().OfType<RigInspector>());
            return Assert.IsType<RigInspectorViewModel>(view.DataContext);
        }
        var vm = await Inspector();
        Assert.Contains(missing.PoseId.ToString()!, vm.PoseNames[vm.PoseIndex]);
        Assert.Contains(missing.AnimationId.ToString()!, vm.MotionNames[vm.MotionIndex]);
        if (resource is null)
        {
            vm.PoseIndex = 0;
            vm = await Inspector();
            Assert.Null(editor.Sequence.Tracks[0].Clips[0].Rig!.PoseId);
            Assert.Equal(missing.AnimationId, editor.Sequence.Tracks[0].Clips[0].Rig!.AnimationId);
            vm.MotionIndex = 0;
        }
        else if (extension == ".nvpose")
        {
            vm.PoseIndex = Array.IndexOf(vm.PoseNames, resource.Name);
            vm = await Inspector();
            Assert.Equal(resource.Id, editor.Sequence.Tracks[0].Clips[0].Rig!.PoseId);
            vm.MotionIndex = 0;
        }
        else
        {
            vm.MotionIndex = Array.IndexOf(vm.MotionNames, resource.Name);
            vm = await Inspector();
            Assert.Equal(resource.Id, editor.Sequence.Tracks[0].Clips[0].Rig!.AnimationId);
            vm.PoseIndex = 0;
        }
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var repaired = editor.Sequence.Tracks[0].Clips[0].Rig!;
        Assert.Null(extension == ".nvpose" ? repaired.AnimationId : repaired.PoseId);
        _ = new RigPlayback(studio.Document, repaired);
    }

    [AvaloniaTheory]
    [InlineData(".nvpose")]
    [InlineData(".nvanim")]
    [InlineData(null)]
    public async Task RemovingAConstraintUsedOutsideActiveClipsDoesNotSave(string? extension)
    {
        await using var app = Open(extension);
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        var key = RigChannels.Target(RigResources.Read<RigAsset>(rig).Constraints[0].Id);
        if (extension is null)
        {
            var editor = Editor(app);
            editor.InsertRig(rig);
            var clip = editor.Sequence.Tracks[0].Clips[0];
            editor.ChangeRig(clip, key, new(180, 110), 0, false);
            editor.Commit(s => ClipComponents.ReplaceContent(s, clip.Id, null));
            Assert.Single(editor.Sequence.Tracks[0].Clips[0].SuspendedRigs!);
        }
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        studio.OpenRig(rig);
        var model = studio.RigEditors[rig.Id];
        model.BoneIndex = 1;
        model.RemoveConstraintCommand.Execute(null);
        var pending = model.ApplyAsync();
        Dispatcher.UIThread.RunJobs();
        var warning = studio.Window.OwnedWindows.SingleOrDefault();
        warning?.Close(2);
        await pending;
        Assert.Null(warning);
        Assert.True(model.Dirty);
        Assert.Contains(key, model.Status);
        Assert.Single(RigResources.Get<RigAsset>(studio.Document, rig.Id).Constraints);
        model.Undo();
        Assert.False(model.Dirty);
    }

    [AvaloniaFact]
    public async Task TestPoseFieldsAndVectorCancellationStayOutOfBindingHistory()
    {
        await using var app = Open();
        var rig = app.Studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        app.Studio.OpenRig(rig);
        var model = app.Studio.RigEditors[rig.Id];
        var draft = model.Draft;
        model.BoneIndex = 1;
        model.Mode = 4;
        var view = Assert.IsType<RigEditorWindow>(app.Studio.Window.Workbench.Editors["rig:" + rig.Id.ToString("N")].Body.Content);
        Dispatcher.UIThread.RunJobs();
        app.Studio.Window.UpdateLayout();
        Assert.False(view.FindControl<ComboBox>("RigParent")!.IsEffectivelyEnabled);
        model.PositionCommand.Execute(new Point(100, 5));
        model.Rotation = 26;
        model.Blend = .25;
        model.IkPositionCommand.Execute(new Point(180, 110));
        model.PreviewTargetCommand.Execute(new Point(175, 125));
        Assert.Equal(new Vector2(175, 125), model.Target);
        model.CancelVectorCommand.Execute(null);
        var ik = draft.Constraints[0];
        var tip = draft.Bones[1];
        var values = model.Frame!.Values;
        Assert.Equal(new Vector2(-5, 5), values[RigChannels.Position(tip.Id)].Vector);
        Assert.Equal(26, values[RigChannels.Rotation(tip.Id)].Scalar);
        Assert.Equal(.25, values[RigChannels.Weight(ik.Id)].Scalar);
        Assert.Equal(new Vector2(180, 110), values[RigChannels.Target(ik.Id)].Vector);
        Assert.Same(draft, model.Draft);
        Assert.False(model.CanUndo);
        Assert.Contains(view.GetVisualDescendants().OfType<VectorEditor>(), editor => editor.X == 100 && editor.Y == 5);
        model.ResetTestCommand.Execute(null);
        Assert.True(view.FindControl<ComboBox>("RigParent")!.IsEffectivelyEnabled);
        Assert.Equal(ik.Target, model.Target);
        Assert.Equal(tip.Rotation, model.Rotation);
        Assert.False(model.Dirty);
    }

    [AvaloniaFact]
    public async Task DraggingWithoutAMeshOrConstraintCannotMoveABone()
    {
        await using var app = Open();
        await app.Studio.ResourceCommandAsync("NewRig", null);
        var model = Assert.Single(app.Studio.RigEditors).Value;
        var original = model.Draft;
        var window = app.Studio.Window;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<RigCanvas>());
        void Drag(int mode)
        {
            model.Mode = mode;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var center = canvas.TranslatePoint(new(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
            var end = center + new Point(20, 15);
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Left);
        }
        foreach (var mode in new[] { 1, 2, 3 })
        {
            Drag(mode);
            Assert.Same(original, model.Draft);
            model.StartDrag();
            model.MoveHandle(new(20, 50), true, false);
            model.MoveHandle(new(45, 100), false, false);
            model.EndDrag(false);
            Assert.Same(original, model.Draft);
            Assert.False(model.CanUndo);
        }
        Drag(0);
        Assert.NotEqual(original.Bones[0].Position, model.Bone.Position);
        model.Undo();
        Assert.Same(original, model.Draft);
    }

    [AvaloniaFact]
    public async Task BoneListUsesParentOrderAndKeepsSelectionByIdentity()
    {
        await using var app = Open();
        await app.Studio.ResourceCommandAsync("NewRig", null);
        var model = Assert.Single(app.Studio.RigEditors).Value;
        var root = model.Bone.Id;
        var key = "rig:" + model.Draft.Id.ToString("N");
        var view = Assert.IsType<RigEditorWindow>(app.Studio.Window.Workbench.Editors[key].Body.Content);
        var list = view.FindControl<ListBox>("RigBones")!;
        model.AddBoneCommand.Execute(null);
        var first = model.Bone.Id;
        model.BoneIndex = 0;
        model.AddBoneCommand.Execute(null);
        var second = model.Bone.Id;
        model.BoneIndex = 1;
        model.AddBoneCommand.Execute(null);
        var child = model.Bone.Id;
        Assert.Equal([root, first, second, child], model.Draft.Bones.Select(b => b.Id));
        Assert.Equal([root, first, child, second], model.Bones.Select(b => b.Id));
        Assert.Equal(2, list.SelectedIndex);
        list.SelectedIndex = 3;
        Assert.Equal(second, model.Bone.Id);
        list.SelectedIndex = 2;
        Assert.Equal(child, model.Bone.Id);
        model.ParentIndex = 3;
        Assert.Equal(second, model.Bone.ParentId);
        Assert.Equal([root, first, second, child], model.Bones.Select(b => b.Id));
        Assert.Equal(3, list.SelectedIndex);
        model.Undo();
        Assert.Equal(first, model.Bone.ParentId);
        Assert.Equal(2, list.SelectedIndex);
    }

    public void Dispose() => folder.Delete(true);
}
