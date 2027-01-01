using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Export.Worker;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigEditorTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-rig-ui-");

    [AvaloniaFact]
    public async Task DraftSurvivesDockingAndSavesValidRigWithoutScripts()
    {
        await using var app = new McpStudioFixture(existing: RigEditorFixture.Create(folder.FullName));
        var studio = app.Studio;
        var workbench = studio.Window.Workbench;
        await studio.ResourceCommandAsync("NewRig", null);
        var vm = Assert.Single(studio.RigEditors).Value;
        var id = vm.Draft.Id;
        var key = "rig:" + id.ToString("N");
        var view = Assert.IsType<RigEditorWindow>(workbench.Editors[key].Body.Content);
        Assert.Same(vm, view.DataContext);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var list = view.FindControl<ListBox>("RigBones")!;
        view.FindControl<ListActions>("BoneActions")!.AddCommand!.Execute(null);
        Assert.Equal(2, vm.Bones.Length);
        Assert.Equal(1, vm.BoneIndex);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        Assert.Equal(2, view.FindControl<ListBox>("RigBones")!.Items.Count);
        Assert.Equal(1, list.SelectedIndex);
        Assert.Equal(1, view.FindControl<ComboBox>("RigParent")!.SelectedIndex);
        vm.AddConstraintCommand.Execute(null);
        vm.AddSlotCommand.Execute(null);
        Assert.True(vm.HasIk);
        Assert.True(vm.HasSlot);
        Assert.True(vm.CanApply, vm.Status);
        list.SelectedIndex = 0;
        Assert.Equal(0, vm.BoneIndex);
        view.FindControl<ComboBox>("RigParent")!.SelectedIndex = 2;
        Assert.Equal(0, view.FindControl<ComboBox>("RigParent")!.SelectedIndex);
        Assert.Equal(0, vm.ParentIndex);
        vm.Mode = 1;
        vm.GenerateCommand.Execute(null);
        var opacity = view.GetLogicalDescendants().OfType<ScalarEditor>().Single(field => field.Name == "RigVertexOpacity");
        opacity.SetCurrentValue(ScalarEditor.ValueProperty, .35);
        Assert.Equal(.35, vm.VertexOpacity);
        vm.VertexIndex = 1;
        Assert.Equal(1, opacity.Value);
        vm.VertexIndex = 0;
        Assert.Equal(.35, opacity.Value);
        vm.Mode = 2;
        vm.AutoWeightCommand.Execute(null);
        var before = vm.Draft;
        vm.StartDrag();
        vm.Paint(new(240, 90));
        vm.EndDrag(true);
        Assert.Same(before, vm.Draft);
        vm.StartDrag();
        vm.Paint(new(240, 90));
        vm.Paint(new(265, 90));
        vm.EndDrag(false);
        var painted = vm.Draft;
        Assert.NotSame(before, painted);
        vm.Undo();
        Assert.Same(before, vm.Draft);
        vm.Redo();
        Assert.Same(painted, vm.Draft);
        vm.Zoom = 1.75;
        workbench.FloatEditor(key);
        workbench.DockEditor(key);
        await studio.ResourceCommandAsync("Open", id);
        Assert.Same(vm, Assert.Single(studio.RigEditors).Value);
        Assert.Equal(1.75, vm.Zoom);
        Assert.True(vm.CanUndo);
        Assert.Equal(2, vm.Mode);
        await vm.ApplyAsync();
        Assert.False(vm.Dirty, vm.Status);
        var saved = RigResources.Get<RigAsset>(studio.Document, id);
        Assert.Equal(2, saved.Bones.Length);
        Assert.Equal(vm.Draft.Constraints, saved.Constraints);
        Assert.Equal(vm.Draft.Slots[0].ImageId, saved.Slots[0].ImageId);
        Assert.Equal(.35, saved.Slots[0].Mesh.Vertices[0].Opacity);
        Assert.True(workbench.CloseEditor(key));
        Assert.True(vm.IsDisposed);
        Assert.Empty(studio.RigEditors);
    }

    [AvaloniaFact]
    public async Task MeshFieldsLoadOnceAndKeepOneUndoPerDrag()
    {
        await using var app = new McpStudioFixture(existing: RigEditorFixture.Create(folder.FullName));
        var studio = app.Studio;
        var window = studio.Window;
        studio.OpenRig(studio.Document.Resources.Single(r => r.Extension == ".nvrig"));
        var vm = Assert.Single(studio.RigEditors).Value;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigEditorWindow>());
        var mesh = view.FindControl<DeferredPanel>("MeshPanel")!;
        Assert.Null(mesh.Child);
        vm.Mode = 1;
        var original = Assert.IsType<InspectorSection>(mesh.Child);
        vm.Mode = 2;
        Assert.False(mesh.IsVisible);
        vm.Mode = 1;
        Assert.Same(original, mesh.Child);
        var field = Assert.Single(mesh.GetLogicalDescendants().OfType<ScalarEditor>(), f => f.Name == "RigVertexOpacity");
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        field.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var handle = field.Drag;
        var point = handle.TranslatePoint(new(8, 8), window)!.Value;
        void Drag()
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseMove(point - new Point(10, 0));
            window.MouseMove(point - new Point(20, 0));
            Assert.Equal(.8, vm.VertexOpacity, 6);
        }
        Drag();
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        window.MouseUp(point, MouseButton.Left);
        Assert.False(vm.CanUndo);
        Assert.Equal(1, vm.VertexOpacity);
        Drag();
        window.MouseUp(point - new Point(20, 0), MouseButton.Left);
        Assert.True(vm.CanUndo);
        vm.Undo();
        Assert.Equal(1, vm.VertexOpacity);
        Assert.False(vm.CanUndo);
    }

    [AvaloniaFact]
    public async Task ProjectWorkspaceRestoresOnlyViewPreferencesAfterFinalDiscard()
    {
        var file = RigEditorFixture.Create(folder.FullName);
        await using var app = new McpStudioFixture(existing: file);
        var studio = app.Studio;
        var resource = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        studio.OpenRig(resource);
        var vm = Assert.Single(studio.RigEditors).Value;
        vm.Mode = 1;
        vm.BoneIndex = 1;
        vm.VertexIndex = 5;
        vm.Wireframe = false;
        vm.Zoom = 1.75;
        vm.BoneName = "Unapplied";
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Assert.True(await studio.RequestCloseAsync(UnsavedPolicy.Discard));
        var reopened = new StudioController(App.CreateMainWindow(), app.Host);
        reopened.Attach(file);
        reopened.Window.Show();
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        var restored = Assert.Single(reopened.RigEditors).Value;
        Assert.Equal("Tip", restored.BoneName);
        Assert.Equal(1, restored.BoneIndex);
        Assert.Equal(5, restored.VertexIndex);
        Assert.Equal(1.75, restored.Zoom);
        Assert.False(restored.Wireframe);
        Assert.Equal(1, restored.Mode);
        Assert.False(restored.Dirty);
    }

    [AvaloniaFact]
    public async Task PreviewTargetDragKeysOnceOrCancelsAndOverrideStaysLocal()
    {
        await using var app = new McpStudioFixture(existing: RigEditorFixture.Create(folder.FullName));
        var studio = app.Studio;
        var window = studio.Window;
        var resource = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        var target = Assert.Single(RigResources.Read<RigAsset>(resource).Constraints);
        var property = RigChannels.Target(target.Id);
        var timeline = (TimelinePanel)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        await studio.ResourceCommandAsync("InsertRig", resource.Id);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        window.ShowPanel(WorkbenchPanel.Preview);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var handles = window.GetVisualDescendants().OfType<PreviewHandles>().Single();
        var outline = PreviewOutline.Resolve(editor, handles.Bounds.Size, Matrix.Identity);
        var rig = RigHandles.Resolve(Assert.IsType<PreviewOutline>(outline));
        Assert.NotNull(rig);
        Point At(Vector2 p) => handles.TranslatePoint(rig.Matrix.Transform(new(p.X, p.Y)), window)!.Value;
        var a = At(target.Target);
        var b = At(new(215, 110));
        var commits = 0;
        editor.Edited += _ => commits++;
        IPointer? pointer = null;
        handles.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
        foreach (var escape in new[] { true, false })
        {
            window.MouseDown(a, MouseButton.Left);
            window.MouseMove(b);
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(editor.FieldPreview);
            Assert.Equal(0, commits);
            if (escape)
            {
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            }
            else
            {
                Assert.NotNull(pointer);
                pointer.Capture(null);
            }
            window.MouseUp(b, MouseButton.Left);
            Assert.Null(editor.FieldPreview);
            Assert.Equal(0, commits);
        }
        window.MouseDown(a, MouseButton.Left);
        window.MouseMove((a + b) * .5);
        window.MouseMove(b);
        window.MouseUp(b, MouseButton.Left);
        Assert.Equal(1, commits);
        async Task Execute(string id)
        {
            var command = window.Commands.Single(item => item.Id == id).Command;
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(command).ExecuteAsync(null);
            await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        }
        await Execute("Undo");
        Assert.Empty(editor.Sequence.Tracks[0].Clips[0].Curves);
        await Execute("Redo");
        var first = editor.Sequence.Tracks[0].Clips[0];
        var curve = Assert.Single(first.Curves);
        Assert.Equal(property, curve.Property);
        var key = Assert.Single(curve.Keys);
        Assert.Equal(215, key.Vector.X, 5);
        Assert.Equal(110, key.Vector.Y, 5);
        editor.InsertRig(resource);
        var second = editor.Sequence.Tracks[0].Clips[0];
        editor.KeyRigOnDrag = false;
        editor.ChangeRig(second, property, new(150, 75), 0, false);
        Assert.Equal(new Vector2(150, 75), editor.Sequence.Tracks[0].Clips[0].Rig!.Overrides[property].Vector);
        Assert.Empty(editor.Sequence.Tracks[0].Clips[0].Curves);
        Assert.Same(first, editor.Sequence.Tracks[1].Clips[0]);
        Assert.Empty(first.Rig!.Overrides);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        editor.Select(new(editor.Sequence.Tracks[1].Id, first.Id));
        window.UpdateLayout();
        window.MouseDown(b, MouseButton.Left);
        window.MouseMove(a);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(editor.FieldPreview);
        editor.Reset();
        window.MouseUp(a, MouseButton.Left);
        Assert.Null(editor.FieldPreview);
        Assert.Equal(curve, editor.Sequence.Tracks[1].Clips[0].Curves.Single());
    }

    [AvaloniaFact]
    public async Task ApplyingSharedChangesRequiresReviewAndCancelingCloseRetainsDirtyDraft()
    {
        await using var app = new McpStudioFixture(existing: RigEditorFixture.Create(folder.FullName));
        var studio = app.Studio;
        var window = studio.Window;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("InsertRig", rig.Id);
        await studio.ResourceCommandAsync("InsertRig", rig.Id);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        studio.OpenRig(rig);
        var vm = studio.RigEditors[rig.Id];
        var key = "rig:" + rig.Id.ToString("N");
        vm.BoneName = "Revised";
        Assert.True(studio.HasDraft);
        var pending = vm.ApplyAsync();
        Dispatcher.UIThread.RunJobs();
        var warning = Assert.Single(window.OwnedWindows);
        window.UpdateLayout();
        var labels = warning.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);
        Assert.Contains(labels, text => text?.Contains("2") == true && text.Contains("Ribbon"));
        warning.Close(2);
        await pending;
        Assert.True(vm.Dirty);
        Assert.Equal("Pivot", RigResources.Get<RigAsset>(studio.Document, rig.Id).Bones[0].Name);
        pending = vm.ApplyAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows).Close(1);
        await pending;
        Assert.False(studio.HasDraft);
        Assert.Equal("Revised", RigResources.Get<RigAsset>(studio.Document, rig.Id).Bones[0].Name);
        vm.BoneName = "Pending";
        Assert.False(window.Workbench.CloseEditor(key));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows).Close(3);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Equal("Pending", studio.RigEditors[rig.Id].BoneName);
        Assert.True(vm.CanUndo);
        var projectClose = studio.PrepareCloseAsync(UnsavedPolicy.Ask);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows).Close(2);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Single(window.OwnedWindows).Close(3);
        Assert.False(await projectClose);
        Assert.True(vm.Dirty);
        Assert.Equal("Pending", vm.BoneName);
        Assert.False(window.Workbench.CloseEditor(key));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows).Close(2);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.True(vm.IsDisposed);
        studio.OpenRig(studio.Document.Resources.Single(r => r.Id == rig.Id));
        Assert.Equal("Revised", studio.RigEditors[rig.Id].BoneName);
    }

    private static MenuItem ContentMenu(RigInspector panel, string name)
    {
        var card = panel.FindAncestorOfType<InspectorCard>()!;
        var menu = card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorCardMenu");
        return Assert.IsType<MenuFlyout>(menu.Flyout).Items.OfType<MenuItem>().Single(item => item.Name == name);
    }

    [AvaloniaFact]
    public async Task InspectorCapturesPoseAndAnimationForPreviewAndSecondClip()
    {
        await using var app = new McpStudioFixture(existing: RigEditorFixture.Create(folder.FullName));
        var studio = app.Studio;
        var window = studio.Window;
        var timeline = (TimelinePanel)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        var resource = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        var ik = RigResources.Read<RigAsset>(resource).Constraints.Single();
        var channel = RigChannels.Target(ik.Id);
        editor.InsertRig(resource);
        var track = editor.Sequence.Tracks[0];
        var clip = track.Clips[0];
        editor.ChangeRig(clip, channel, new(180, 100), 0, false);
        editor.ChangeRig(clip, channel, new(200, 120), 2, false);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        RigInspector Inspector()
        {
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return Assert.Single(window.GetVisualDescendants().OfType<RigInspector>());
        }
        ContentMenu(Inspector(), "Rig.StorePose").Command!.Execute(null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var pose = studio.Document.Resources.Single(RigResources.IsPose);
        Assert.Equal(".nvanim", pose.Extension);
        Assert.StartsWith(RigAssetPaths.Folder(resource, pose.Extension) + "/", pose.Path);
        Assert.Equal(0, RigResources.Read<RigAnimation>(pose).Duration);
        Assert.Equal(new Vector2(180, 100), RigResources.Read<RigPose>(pose).Values[channel].Vector);
        ContentMenu(Inspector(), "Rig.Extract").Command!.Execute(null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var motion = studio.Document.Resources.Single(r => r.Extension == ".nvanim" && r.Id != pose.Id);
        Assert.Equal(Path.GetDirectoryName(pose.Path), Path.GetDirectoryName(motion.Path));
        await studio.ResourceCommandAsync("Open", motion.Id);
        var preview = studio.MotionEditors[motion.Id];
        Assert.Empty(studio.RigEditors);
        preview.PreviewTime = 2;
        Assert.Equal(new Vector2(200, 120), preview.Frame!.Values[channel].Vector);
        await studio.ResourceCommandAsync("Open", pose.Id);
        preview = studio.MotionEditors[pose.Id];
        Assert.Equal(0, preview.Duration);
        Assert.Equal(new Vector2(180, 100), preview.Frame!.Values[channel].Vector);
        Assert.False(preview.Dirty);
        editor.InsertRig(resource);
        await studio.ResourceCommandAsync("Apply", motion.Id);
        var applied = editor.Sequence.Tracks[0].Clips[0];
        Assert.Equal(motion.Id, applied.Rig!.AnimationId);
        Assert.Empty(applied.Curves);
        Assert.Null(editor.Sequence.Tracks[1].Clips[0].Rig!.AnimationId);
        Assert.Equal(2, editor.Sequence.Tracks[1].Clips[0].Curves[0].Keys.Length);
    }

    [AvaloniaFact]
    public async Task BlankProjectThroughBindingImageSwapAnimationReuseSaveAsAndWorkerExport()
    {
        var token = TestContext.Current.CancellationToken;
        await using var app = new McpStudioFixture(new ProjectDocument("Stage", 320, 180, new(30)));
        var studio = app.Studio;
        var window = studio.Window;
        var timeline = (TimelinePanel)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        Assert.DoesNotContain(studio.Document.Resources, r => r.Extension == ".nvrig");
        string Layer(string name, SKRect bounds, SKColor color)
        {
            using var pixels = new SKBitmap(320, 180);
            using var ink = new SKPaint { Color = color };
            using var canvas = new SKCanvas(pixels);
            canvas.Clear(SKColors.Transparent);
            canvas.DrawRect(bounds, ink);
            var path = Path.Combine(folder.FullName, name + ".png");
            using var data = pixels.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
            return path;
        }
        var imported = await studio.ImportMediaAsync([
            Layer("Keys", new(0, 106, 320, 119), SKColors.Yellow),
            Layer("Shoulder", new(70, 80, 154, 100), SKColors.Blue),
            Layer("Sleeve", new(134, 80, 199, 100), SKColors.Blue),
            Layer("Cuff", new(188, 79, 202, 101), SKColors.Purple),
            Layer("Open", new(197, 82, 223, 98), SKColors.Red),
            Layer("Closed", new(197, 82, 216, 98), SKColors.Lime),
            Layer("Rim", new(0, 117, 320, 125), SKColors.Navy)
        ], true);
        Assert.Equal(7, imported.Length);
        await studio.ResourceCommandAsync("NewRig", null);
        var vm = Assert.Single(studio.RigEditors).Value;
        vm.BoneName = "Shoulder";
        vm.PositionCommand.Execute(new Point(80, 90));
        vm.Length = 64;
        vm.AddBoneCommand.Execute(null);
        vm.BoneName = "Elbow";
        vm.AddConstraintCommand.Execute(null);
        var target = RigChannels.Target(vm.Constraint!.Id);
        vm.AddBoneCommand.Execute(null);
        vm.BoneName = "Keyboard";
        vm.ParentIndex = 0;
        int Image(int index) => Array.FindIndex(vm.Images, a => a.Id == imported[index].Id);
        void Slot(int image, int bone)
        {
            vm.BoneIndex = bone;
            vm.ImageIndex = Image(image);
            vm.AddSlotCommand.Execute(null);
            Assert.Equal(imported[image].Id, vm.Slot!.ImageId);
        }
        Slot(0, 2);
        Slot(1, 0);
        Slot(2, 1);
        vm.Mode = 1;
        vm.GenerateCommand.Execute(null);
        vm.MeshTool = RigMeshTool.Insert;
        vm.EditFace(new(149, 89));
        Assert.Equal((vm.Rows + 1) * (vm.Columns + 1) + 1, vm.Slot!.Mesh.Vertices.Length);
        Slot(3, 1);
        Slot(4, 1);
        var swap = RigChannels.Image(vm.Slot!.Id);
        vm.ImageIndex = Image(5);
        vm.AddAlternativeCommand.Execute(null);
        Assert.Equal(imported[5].Id, Assert.Single(vm.Slot.Alternatives));
        Slot(6, 2);
        await vm.ApplyAsync();
        Assert.False(vm.Dirty, vm.Status);
        var rigId = vm.Draft.Id;
        var rig = studio.Document.Resources.Single(r => r.Id == rigId);
        Assert.True(window.Workbench.CloseEditor("rig:" + rigId.ToString("N")));
        editor.InsertRig(rig);
        var firstTrack = editor.Sequence.Tracks[0];
        var first = firstTrack.Clips[0];
        editor.ChangeRig(first, target, new(208, 90), 0, false);
        editor.ChangeRig(first, target, new(200, 114), 1, false);
        editor.ChangeRig(first, swap, 0, 0, false);
        editor.ChangeRig(first, swap, 1, 1, false);
        await app.Host.Tasks.DrainAsync(token);
        editor.Select(new(firstTrack.Id, first.Id));
        window.ShowPanel(WorkbenchPanel.Properties);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var inspector = Assert.Single(window.GetVisualDescendants().OfType<RigInspector>());
        ContentMenu(inspector, "Rig.Extract").Command!.Execute(null);
        await app.Host.Tasks.DrainAsync(token);
        var motion = studio.Document.Resources.Single(r => r.Extension == ".nvanim");
        editor.InsertRig(rig);
        await studio.ResourceCommandAsync("Apply", motion.Id);
        var second = editor.Sequence.Tracks[0].Clips[0];
        Assert.Equal(motion.Id, second.Rig!.AnimationId);
        editor.Commit(sequence => TimelineEdit.Resize(sequence, second.Id, 0, 2.5, stretch: true));
        editor.Commit(sequence => TimelineEdit.Move(sequence, second.Id, sequence.Tracks[0].Id, 5));
        editor.KeyRigOnDrag = false;
        editor.ChangeRig(second, target, new(203, 100), 0, false);
        Assert.Equal(2, editor.Sequence.Tracks[0].Clips[0].Speed);
        Assert.Equal(1, editor.Sequence.Tracks[1].Clips[0].Speed);
        Assert.Empty(editor.Sequence.Tracks[1].Clips[0].Rig!.Overrides);
        await app.Host.Tasks.DrainAsync(token);
        var copy = await app.InvokeAsync("project_save_as", new { parentDirectory = app.Root, name = "Independent" });
        var file = ProjectStore.Open(copy.GetProperty("path").GetString()!);
        Assert.All(file.Document.Assets, image =>
        {
            Assert.StartsWith(file.DirectoryPath + Path.DirectorySeparatorChar, AssetCatalog.Resolve(file, image));
            Assert.True(File.Exists(AssetCatalog.Resolve(file, image)));
        });
        Assert.True(ResourceReferences.IsReferenced(file.Document, imported[5].Id));
        Assert.True(ResourceReferences.IsReferenced(file.Document, motion.Id));
        Assert.Equal(6, RigResources.Get<RigAsset>(file.Document, rigId).Slots.Length);
        using var pipeline = await FramePipeline.LoadAsync(file, token);
        async Task<SKColor[]> Draw(int frame)
        {
            var draw = await pipeline.EvaluatePreviewAsync(new(frame, new(30)), token, new());
            using var pixels = new SKBitmap(320, 180);
            using var canvas = new SKCanvas(pixels);
            draw(canvas);
            return pixels.Pixels;
        }
        var rest = await Draw(0);
        Assert.Equal(SKColors.Red, rest[90 * 320 + 208]);
        Assert.Equal(SKColors.Blue, rest[90 * 320 + 144]);
        Assert.Equal(SKColors.Purple, rest[90 * 320 + 195]);
        var down = await Draw(30);
        Assert.Equal(SKColors.Lime, down[114 * 320 + 200]);
        Assert.Equal(SKColors.Yellow, down[114 * 320 + 230]);
        Assert.Equal(SKColors.Navy, down[118 * 320 + 200]);
        var replay = await Draw(165);
        Assert.Equal(SKColors.Lime, replay[100 * 320 + 203]);
        Assert.Equal(down, await Draw(30));
        using var frozen = await VersionExport.FreezeAsync(file, false, token: token);
        var output = ExportTarget.Frame(Path.Combine(folder.FullName, "Rendered.png"), 30);
        await VideoExport.RunFrozenAsync(frozen, output, token, null, false, false, null, null, null, null);
        using var result = SKBitmap.Decode(output.FullPath);
        Assert.Equal(down, result.Pixels);
    }

    [AvaloniaFact]
    public void MappingMatchesUsedChannelsAndRequiresExplicitSelectionForMissingBones()
    {
        var file = RigEditorFixture.Create(folder.FullName);
        var asset = RigResources.Read<RigAsset>(file.Document.Resources.Single());
        var baseBone = asset.Bones[0];
        var endBone = asset.Bones[1];
        var root = baseBone with { Id = Guid.NewGuid() };
        var tip = endBone with { Id = Guid.NewGuid(), ParentId = root.Id, Name = "Alternate" };
        var target = new RigAsset(Guid.NewGuid(), 320, 180) { Bones = [tip, root] };
        var review = new RigMappingViewModel(asset, target,
            [RigChannels.Position(baseBone.Id), RigChannels.Rotation(baseBone.Id), RigChannels.Rotation(endBone.Id)],
            new Dictionary<Guid, Guid>());
        Assert.Equal(2, review.Rows.Length);
        Assert.Equal(root.Id, review.Rows[0].Selected.Id);
        Assert.False(review.CanApply);
        var row = review.Rows[1];
        row.Selected = row.Choices.Single(c => c.Id == root.Id);
        Assert.False(review.CanApply);
        row.Selected = row.Choices.Single(c => c.Id == tip.Id);
        Assert.True(review.CanApply);
        var pose = new RigPose(Guid.NewGuid(), asset.Id, new() { [RigChannels.Rotation(endBone.Id)] = 15 });
        var rig = new RigInstance(target.Id) { Mapping = review.Commit(new Dictionary<Guid, Guid>()), PoseId = pose.Id };
        var frame = new RigBinding(target).Evaluate(rig, 0, pose);
        Assert.Equal(15, frame.Joints[tip.Id].Rotation);
    }

    public void Dispose() => folder.Delete(true);
}
