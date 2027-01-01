using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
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

    [AvaloniaFact]
    public async Task SlotImageReferenceKeepsCandidateSeparateFromTheBaseImageAndAlternatives()
    {
        var file = RigEditorFixture.Create(folder.FullName);
        var image = file.Document.Assets.Single();
        var other = image with { Id = Guid.NewGuid(), Path = "Assets/Alternate.png" };
        File.Copy(Path.Combine(folder.FullName, image.Path), Path.Combine(folder.FullName, other.Path));
        file = ProjectStore.Persist(file with { Document = file.Document with { Assets = [image, other] } });
        await using var app = new McpStudioFixture(existing: file);
        var studio = app.Studio;
        var window = studio.Window;
        var rig = studio.Document.Resources.Single();
        studio.OpenRig(rig);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var model = studio.RigEditors[rig.Id];
        var slots = window.GetVisualDescendants().OfType<RigEditorWindow>().Single().FindControl<InspectorSection>("SlotSection")!;
        Assert.False(slots.IsExpanded);
        slots.IsExpanded = true;
        window.UpdateLayout();
        var field = window.GetVisualDescendants().OfType<AssetReferencePicker>().Single(p => p.Picker.Name == "SlotImage");
        var tree = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, tree.Model.Find(other.Id)!));
        var drop = new DragEventArgs(DragDrop.DropEvent, data, field, default, KeyModifiers.None);
        field.RaiseEvent(drop);
        Assert.Equal(DragDropEffects.Copy, drop.DragEffects);
        Assert.Equal(other.Id, model.Images[model.ImageIndex].Id);
        Assert.Equal(image.Id, model.Slot!.ImageId);
        Assert.False(model.Dirty);
        model.AddAlternativeCommand.Execute(null);
        Assert.Equal(other.Id, Assert.Single(model.Slot!.Alternatives));
        Assert.Equal(image.Id, model.Slot.ImageId);
        model.Undo();
        Assert.Empty(model.Slot!.Alternatives);
        field.Picker.SelectedItem = other.Name;
        model.AssignImageCommand.Execute(null);
        Assert.Equal(other.Id, model.Slot!.ImageId);
        model.Undo();
        Assert.Equal(image.Id, model.Slot!.ImageId);
        Assert.Equal(image.Name, field.Picker.SelectedItem);
    }

    [AvaloniaFact]
    public async Task RigReferencesRejectWrongTypesAndCancelMappingWithoutChangingTheClip()
    {
        var file = RigEditorFixture.Create(folder.FullName);
        var rig = file.Document.Resources.Single();
        var other = RigResources.Read<RigAsset>(rig) with { Id = Guid.NewGuid() };
        var action = new RigAnimation(Guid.NewGuid(), rig.Id, 1, []);
        var pose = new RigPose(Guid.NewGuid(), other.Id, new() { [RigChannels.Target(other.Constraints[0].Id)] = new Vector2(120, 75) });
        file = AssetDatabase.SaveResources(file with
        {
            Document = file.Document with
            {
                Resources = [rig, new(other.Id, "Assets/Other.nvrig", JsonSerializer.Serialize(other)),
                    new(action.Id, "Assets/Reach.nvanim", RigResources.Write(action)),
                    new(pose.Id, "Assets/Other.nvpose", JsonSerializer.Serialize(pose))]
            }
        });
        await using var app = new McpStudioFixture(existing: file);
        var studio = app.Studio;
        var window = studio.Window;
        var editor = Editor(app);
        editor.InsertRig(rig);
        var clip = editor.Sequence.Tracks[0].Clips[0];
        window.ShowPanel(WorkbenchPanel.Properties);
        var tree = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        AssetReferencePicker Field(string name)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return window.GetVisualDescendants().OfType<AssetReferencePicker>().Single(item => item.Picker.Name == name);
        }
        DragDropEffects Drop(AssetReferencePicker field, Guid id)
        {
            using var data = new DataTransfer();
            data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, tree.Model.Find(id)!));
            var drop = new DragEventArgs(DragDrop.DropEvent, data, field, default, KeyModifiers.None);
            field.RaiseEvent(drop);
            return drop.DragEffects;
        }
        var token = TestContext.Current.CancellationToken;
        await app.Host.Tasks.DrainAsync(token);
        var original = studio.Document;
        var poseField = Field("RigPose");
        Assert.Equal(DragDropEffects.None, Drop(poseField, action.Id));
        Assert.Equal(DragDropEffects.None, Drop(Field("RigMotion"), pose.Id));
        poseField.Picker.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows.OfType<RigMappingDialog>()).Close(false);
        await app.Host.Tasks.DrainAsync(token);
        Assert.Same(original, studio.Document);
        Assert.Equal(0, Field("RigPose").Picker.SelectedIndex);
        Assert.True(Field("RigPose").IsEffectivelyEnabled);
        var motion = Field("RigMotion");
        motion.FindControl<Button>("BrowseAsset")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows.OfType<AssetSelectionWindow>());
        var choices = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
        Assert.Contains(choices.Matches, item => item.Id == action.Id && item.Available);
        Assert.DoesNotContain(choices.Matches, item => item.Id == pose.Id);
        dialog.Close();
        Assert.Same(original, studio.Document);
        Assert.Equal(DragDropEffects.Copy, Drop(motion, action.Id));
        await app.Host.Tasks.DrainAsync(token);
        Assert.Equal(action.Id, editor.Sequence.Tracks[0].Clips[0].Rig!.AnimationId);
        var button = Field("RigMotion").FindControl<Button>("AssetPreviewField")!;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(tree.Model.Find(action.Id)!.IsPinged);
        Assert.Equal(clip.Id, editor.Selection.ClipId);
        using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        button.RaiseEvent(new PointerPressedEventArgs(button, mouse, window, point, 0, down, KeyModifiers.None, 2));
        await app.Host.Tasks.DrainAsync(token);
        Assert.Contains(action.Id, studio.MotionEditors.Keys);
        Assert.Empty(studio.RigEditors);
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
        async Task<(ComboBox Pose, ComboBox Motion)> Inspector()
        {
            await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            editor.Select(new(track.Id, clip.Id));
            studio.Window.ShowPanel(WorkbenchPanel.Properties);
            Dispatcher.UIThread.RunJobs();
            studio.Window.UpdateLayout();
            var view = Assert.Single(studio.Window.GetVisualDescendants().OfType<RigInspector>());
            var references = view.GetVisualDescendants().OfType<AssetReferencePicker>().ToArray();
            Assert.Equal(2, references.Length);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "RigOpen" || Equals(button.Content, UiLanguage.Get("RigAnimator.New")) ||
                    Equals(button.Content, UiLanguage.Get("Rig.Extract")));
            return (references.Single(r => r.Picker.Name == "RigPose").Picker,
                references.Single(r => r.Picker.Name == "RigMotion").Picker);
        }
        var fields = await Inspector();
        Assert.Contains(missing.PoseId.ToString()!, fields.Pose.SelectedItem!.ToString());
        Assert.Contains(missing.AnimationId.ToString()!, fields.Motion.SelectedItem!.ToString());
        if (resource is null)
        {
            fields.Pose.SelectedIndex = 0;
            fields = await Inspector();
            Assert.Null(editor.Sequence.Tracks[0].Clips[0].Rig!.PoseId);
            Assert.Equal(missing.AnimationId, editor.Sequence.Tracks[0].Clips[0].Rig!.AnimationId);
            fields.Motion.SelectedIndex = 0;
        }
        else if (extension == ".nvpose")
        {
            fields.Pose.SelectedItem = resource.Name;
            fields = await Inspector();
            Assert.Equal(resource.Id, editor.Sequence.Tracks[0].Clips[0].Rig!.PoseId);
            fields.Motion.SelectedIndex = 0;
        }
        else
        {
            fields.Motion.SelectedItem = resource.Name;
            fields = await Inspector();
            Assert.Equal(resource.Id, editor.Sequence.Tracks[0].Clips[0].Rig!.AnimationId);
            fields.Pose.SelectedIndex = 0;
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
        model.ParentIndex = 0;
        Assert.Equal(1, model.ParentIndex);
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
        Assert.True(model.CanUndo);
        model.Undo();
        Assert.Equal(ik.Target, model.Target);
        Assert.Equal(.25, model.Blend);
        model.Redo();
        Assert.Equal(new Vector2(180, 110), model.Target);
        Assert.Same(draft, model.Draft);
        Assert.Contains(view.GetVisualDescendants().OfType<VectorEditor>(), editor => editor.X == 100 && editor.Y == 5);
        model.ResetTestCommand.Execute(null);
        Assert.False(model.CanUndo);
        Assert.False(model.CanRedo);
        Assert.True(view.FindControl<ComboBox>("RigParent")!.IsEffectivelyEnabled);
        Assert.Equal(ik.Target, model.Target);
        Assert.Equal(tip.Rotation, model.Rotation);
        Assert.False(model.Dirty);
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task RotationDragUsesOneLocalUndoEvenWhenFloating(bool preview, bool floating)
    {
        await using var app = Open();
        var studio = app.Studio;
        await studio.ResourceCommandAsync("NewRig", null);
        var model = Assert.Single(studio.RigEditors).Value;
        var draft = model.Draft;
        var key = "rig:" + draft.Id.ToString("N");
        var workbench = studio.Window.Workbench;
        model.TransformTool = 2;
        model.Mode = preview ? 4 : 0;
        if (floating)
        {
            workbench.FloatEditor(key);
        }
        Dispatcher.UIThread.RunJobs();
        var view = Assert.IsType<RigEditorWindow>(workbench.Editors[key].Body.Content);
        var window = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(view));
        Assert.Equal(floating, window != studio.Window);
        window.UpdateLayout();
        var canvas = view.FindControl<RigCanvas>("RigCanvas")!;
        var center = canvas.TranslatePoint(new(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
        var radius = model.Bone.Length * model.Zoom * Math.Min((canvas.Bounds.Width - 20) / draft.Width,
            (canvas.Bounds.Height - 20) / draft.Height);
        var start = center + new Point(radius, 0);
        var end = center + new Point(radius, radius);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(center + new Point(radius, radius / 2));
        window.MouseMove(end);
        window.MouseUp(end, MouseButton.Left);
        Assert.Equal(45, model.Rotation, 5);
        Assert.Equal(!preview, model.Dirty);
        Assert.True(model.CanUndo);
        var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        void Press(Key code, RawInputModifiers modifiers)
        {
            window.KeyPress(code, modifiers, PhysicalKey.None, null);
            window.KeyRelease(code, modifiers, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }
        Press(Key.Z, primary);
        Assert.Equal(0, model.Rotation);
        Assert.Same(draft, model.Draft);
        Assert.False(model.CanUndo);
        Assert.True(model.CanRedo);
        Press(Key.Z, primary);
        Assert.Same(model, studio.RigEditors[draft.Id]);
        Assert.Contains(studio.Document.Resources, resource => resource.Id == draft.Id);
        Press(Key.Z, primary | RawInputModifiers.Shift);
        Assert.Equal(45, model.Rotation, 5);
        studio.Window.SetShortcuts(new Dictionary<string, string> { ["Undo"] = "F8" });
        Press(Key.F8, RawInputModifiers.None);
        Assert.Equal(0, model.Rotation);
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
            model.MoveHandle(new(20, 50), true);
            model.MoveHandle(new(45, 100), false);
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
