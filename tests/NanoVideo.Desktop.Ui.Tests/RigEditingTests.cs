using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigEditingTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-rig-editing-");

    private McpStudioFixture Open() => new(existing: RigEditorFixture.Create(folder.FullName));

    [Fact]
    public void MeshDiagnosticsSeparateRotationFromStretchAndFlagUnboundOrFlippedGeometry()
    {
        Vector2 x = new(1, 0);
        Vector2 y = new(0, 1);
        var rotated = RigEditorDiagnostic.Compare(default, x, y, new(2, 3), new(2, 4), new(1, 3));
        Assert.False(rotated.Flipped);
        Assert.Equal(1, rotated.Stretch, 8);
        var stretched = RigEditorDiagnostic.Compare(default, x, y, default, x * 2, y);
        Assert.False(stretched.Flipped);
        Assert.Equal(2, stretched.Stretch);
        Assert.True(RigEditorDiagnostic.Compare(default, x, y, default, y, x).Flipped);
        var id = Guid.NewGuid();
        HashSet<Guid> ids = [id];
        Assert.False(RigEditorDiagnostic.Unbound(new(default, default, [new(id, 1)]), ids));
        Assert.True(RigEditorDiagnostic.Unbound(new(default, default, [new(Guid.NewGuid(), 1)]), ids));
        Assert.True(RigEditorDiagnostic.Unbound(new(default, default, []), ids));
    }

    [AvaloniaFact]
    public async Task TreeDragUsesStableIdsAndLocalMasksRemainSeparateFromTheSharedRig()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        studio.OpenRig(rig);
        var vm = Assert.Single(studio.RigEditors).Value;
        var window = studio.Window;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigEditorWindow>());
        var bones = view.FindControl<ReorderList>("RigBones")!;
        double LabelX(string text) => bones.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Text == text).TranslatePoint(default, bones)!.Value.X;
        Assert.Equal(10, LabelX("Tip") - LabelX("Pivot"), 3);
        var list = view.FindControl<ReorderList>("RigLayers")!;
        var first = vm.Slot!.Id;
        vm.AddSlotCommand.Execute(null);
        var second = vm.Slot!.Id;
        vm.AddSlotCommand.Execute(null);
        var third = vm.Slot!.Id;
        vm.SelectNodes(true, [first, second]);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.Equal(2, list.SelectedItems!.Count);
        var grips = list.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "PART_Grip")
            .OrderBy(b => b.TranslatePoint(default, window)!.Value.Y).ToArray();
        Assert.Equal(3, grips.Length);
        var from = grips[0].TranslatePoint(new(8, 8), window)!.Value;
        var to = grips[2].TranslatePoint(new(8, grips[2].Bounds.Height - 3), window)!.Value;
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        Assert.Equal([third, first, second], vm.Draft.Slots.Select(s => s.Id));
        Assert.Equal(first, vm.Slot!.Id);
        vm.Undo();
        Assert.Equal([first, second, third], vm.Draft.Slots.Select(s => s.Id));
        Assert.Equal(first, vm.Slot!.Id);

        var before = vm.Draft;
        vm.ToggleNode(vm.LayerTree[0], "lock");
        vm.ToggleNode(vm.LayerTree[0], "visible");
        vm.VertexOpacity = .25;
        Assert.Equal(1, vm.VertexOpacity);
        Assert.False(vm.ShowLayer(second));
        Assert.Equal(0, vm.VisibleFrame(vm.Frame!).Opacity(vm.Slot));
        Assert.Equal(1, vm.Frame!.Opacity(vm.Slot));
        Assert.Same(before, vm.Draft);
        vm.Isolate = true;
        Assert.False(vm.ShowLayer(third));

        vm.ToggleNode(vm.Bones[0], "expand");
        Assert.Single(vm.Bones);
        vm.TreeFilter = "Tip";
        Assert.Equal(2, vm.Bones.Length);
        Assert.Empty(vm.LayerTree);
        vm.TreeFilter = "";
        vm.TransformTool = 3;
        vm.TreeWidth = new(1.6, GridUnitType.Star);
        var state = RigEditorState.Capture(vm);
        vm.ToggleNode(vm.LayerTree[0], "lock");
        vm.ToggleNode(vm.LayerTree[0], "visible");
        vm.SelectNodes(true, [third]);
        vm.Isolate = false;
        vm.TransformTool = 0;
        RigEditorState.Restore(vm, state);
        Assert.Equal(2, vm.SelectedLayers.Count);
        Assert.False(vm.LayerEditable);
        Assert.False(vm.ShowLayer(first));
        Assert.False(vm.ShowLayer(third));
        Assert.Single(vm.Bones);
        Assert.Equal(3, vm.TransformTool);
        Assert.Equal(1.6, vm.TreeWidth.Value, 6);
        Assert.Same(before, vm.Draft);
    }

    [AvaloniaFact]
    public async Task RejectedBoneReordersLogEachAttemptWithoutChangingTheDraft()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        studio.OpenRig(rig);
        var vm = studio.RigEditors[rig.Id];
        vm.Mode = 2;
        vm.BoneIndex = 1;
        var draft = vm.Draft;
        var window = studio.Window;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigEditorWindow>());
        var bones = view.FindControl<ReorderList>("RigBones")!;
        Assert.Equal(1, bones.SelectedIndex);
        Assert.True(bones.ContainerFromIndex(1)!.Focus());
        var console = studio.ConsoleModel;
        console.ShowHistory = true;
        console.Collapse = false;
        var message = UiLanguage.Get("RigEditor.Siblings");
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
            window.KeyRelease(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
            studio.FlushConsole();
            window.UpdateLayout();
            var warnings = console.Rows.Where(row => row.AssetId == rig.Id && row.Message == message).ToArray();
            Assert.Equal(attempt, warnings.Length);
            Assert.All(warnings, row => Assert.True(row.Warning));
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == message);
            Assert.Same(draft, vm.Draft);
            Assert.False(vm.CanUndo);
        }
    }

    [AvaloniaFact]
    public async Task WeightBrushButtonsChooseOneToolAndCanvasStrokesUseItWithoutModifiers()
    {
        await using var app = Open();
        var studio = app.Studio;
        studio.OpenRig(studio.Document.Resources.Single(r => r.Extension == ".nvrig"));
        var vm = Assert.Single(studio.RigEditors).Value;
        vm.Mode = 2;
        vm.BrushRadius = 12;
        vm.BrushStrength = .4;
        var window = studio.Window;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigEditorWindow>());
        var canvas = view.FindControl<RigCanvas>("RigCanvas")!;
        Assert.Null(ToolTip.GetTip(canvas));
        var tools = view.FindControl<DeferredPanel>("WeightsPanel")!.GetVisualDescendants().OfType<RadioButton>().ToArray();
        Assert.Equal(3, tools.Length);
        Assert.Equal("AddBrush", Assert.Single(tools, tool => tool.IsChecked == true).Name);

        void Select(RigWeightBrush brush)
        {
            var button = Assert.Single(tools, tool => tool.Name == $"{brush}Brush");
            button.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var position = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
            window.MouseDown(position, MouseButton.Left);
            window.MouseUp(position, MouseButton.Left);
            Assert.Equal(brush, vm.Brush);
            Assert.Same(button, Assert.Single(tools, tool => tool.IsChecked == true));
        }

        double Stroke(RawInputModifiers modifiers = RawInputModifiers.None)
        {
            var start = canvas.TranslatePoint(new Rect(canvas.Bounds.Size).Center, window)!.Value;
            var end = start + new Vector(1, 0);
            window.MouseDown(start, MouseButton.Left, modifiers);
            window.MouseMove(end, modifiers | RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            return vm.Weight;
        }

        var initial = vm.Draft;
        Select(RigWeightBrush.Erase);
        Select(RigWeightBrush.Erase);
        Assert.False(vm.CanUndo);
        Assert.Equal(0, Stroke(), 6);
        vm.Undo();
        Assert.Same(initial, vm.Draft);
        Assert.False(vm.CanUndo);
        Assert.Equal(.5, vm.Weight, 6);
        Select(RigWeightBrush.Add);
        Assert.Equal(1, Stroke(RawInputModifiers.Shift), 6);
        Select(RigWeightBrush.Smooth);
        var smoothed = Stroke();
        Assert.InRange(smoothed, .51, .99);
        vm.Undo();
        Assert.Equal(1, vm.Weight, 6);
    }

    [AvaloniaFact]
    public async Task LockedInfluencesSurviveBrushAndSmoothingAndRotationToolPreservesLength()
    {
        await using var app = Open();
        var studio = app.Studio;
        studio.OpenRig(studio.Document.Resources.Single(r => r.Extension == ".nvrig"));
        var vm = Assert.Single(studio.RigEditors).Value;
        vm.TransformTool = 2;
        var length = vm.Bone.Length;
        vm.MoveHandle(new(55, 190), false);
        Assert.Equal(length, vm.Bone.Length);
        Assert.Equal(90, vm.Bone.Rotation);
        vm.Mode = 2;
        var other = vm.Draft.Bones[1].Id;
        double[] Weights() => vm.Slot!.Mesh.Vertices.Select(v => v.Weights.FirstOrDefault(w => w.BoneId == other).Weight).ToArray();
        var initial = Weights();
        vm.LockOthersCommand.Execute(null);
        vm.Paint(new(45, 90));
        vm.Brush = RigWeightBrush.Smooth;
        vm.Paint(new(45, 90));
        Assert.Equal(initial, Weights());
        vm.ReleaseWeightsCommand.Execute(null);
        vm.Paint(new(45, 90));
        Assert.NotEqual(initial, Weights());
        Assert.All(vm.Slot!.Mesh.Vertices, v => Assert.Equal(1, v.Weights.Sum(w => w.Weight), 6));
        vm.Mode = 4;
        vm.ShowDiagnostics = true;
        vm.ShowInfluence = true;
        using var capture = studio.Window.CaptureRenderedFrame();
        Assert.NotNull(capture);
    }

    [AvaloniaFact]
    public async Task PoseRotationUndoIsIndependentOfBindingAndPreservesRedoOnCancelledDrags()
    {
        await using var app = Open();
        await app.Studio.ResourceCommandAsync("NewRig", null);
        var vm = Assert.Single(app.Studio.RigEditors).Value;
        var original = vm.Draft;
        vm.Rotation = 12;
        var binding = vm.Draft;
        vm.Mode = 4;
        Assert.False(vm.CanUndo);
        vm.StartDrag();
        vm.Rotation = 18;
        vm.Rotation = 25;
        vm.EndDrag(false);
        vm.StartDrag();
        vm.Rotation = 42;
        vm.EndDrag(false);
        vm.Undo();
        Assert.Equal(25, vm.Rotation);
        foreach (var cancel in new[] { true, false })
        {
            vm.StartDrag();
            vm.Rotation = 32;
            if (!cancel)
            {
                vm.Rotation = 25;
            }
            vm.EndDrag(cancel);
            Assert.Equal(25, vm.Rotation);
            Assert.True(vm.CanRedo);
        }
        vm.Redo();
        Assert.Equal(42, vm.Rotation);
        vm.Undo();
        vm.Undo();
        Assert.Equal(12, vm.Rotation);
        Assert.False(vm.CanUndo);
        vm.Rotation = -8;
        Assert.False(vm.CanRedo);
        Assert.Same(binding, vm.Draft);
        vm.ResetTestCommand.Execute(null);
        Assert.Equal(12, vm.Rotation);
        vm.Undo();
        Assert.Same(original, vm.Draft);
        vm.Mode = 4;
        Assert.False(vm.CanUndo);
        Assert.False(vm.CanRedo);
    }

    [AvaloniaFact]
    public async Task VectorRecordingAndGroupEditsPreserveIndependentCurvesAndUseOneUndoStep()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        var bone = vm.Binding!.Asset.Bones[0];
        var position = RigChannels.Position(bone.Id);
        var angle = RigChannels.Rotation(bone.Id);
        vm.SelectChannel(position);
        vm.Recording = true;
        vm.PreviewTime = .1;
        vm.BeginPoseEdit();
        vm.KeyX = 3;
        vm.KeyY = 8;
        Assert.False(vm.Dirty);
        Assert.Equal(new Vector2(3, 8), vm.Frame!.Values[position].Vector);
        vm.FinishPoseEdit(true);
        Assert.Equal(default, vm.Frame!.Values[position].Vector);
        Assert.False(vm.CanUndo);
        vm.BeginPoseEdit();
        vm.KeyX = 2;
        vm.KeyY = 5;
        vm.InterpolationIndex = (int)InterpolationKind.Cubic;
        vm.InterpolationYIndex = (int)InterpolationKind.Step;
        vm.OutSlope = 2;
        vm.InSlopeY = -3;
        vm.FinishPoseEdit(false);
        var key = Assert.Single(Assert.Single(vm.Draft.Animation!.Curves).Keys);
        Assert.Equal(InterpolationKind.Step, key.InterpolationY);
        Assert.Equal(InterpolationKind.Cubic, key.Interpolation);
        Assert.Equal(2, key.OutTangent);
        Assert.Equal(-3, key.InTangentY);
        vm.Undo();
        Assert.False(vm.CanUndo);
        Assert.False(vm.Dirty);
        vm.Redo();
        vm.SelectChannel(angle);
        vm.PreviewTime = .2;
        vm.KeyX = 35;
        Assert.Equal(2, vm.Draft.Animation!.Curves.Length);
        vm.SelectKeys([new(position, .1), new(angle, .2)]);
        vm.CopyKeys();
        vm.PreviewTime = .5;
        vm.PasteKeys();
        Assert.All(vm.Draft.Animation!.Curves, c => Assert.Equal(2, c.Keys.Length));
        Assert.Equal(2, vm.SelectedKeys.Count);
        var beforeMove = vm.Draft;
        vm.MoveKeys(-.4);
        Assert.Same(beforeMove, vm.Draft);
        vm.MoveKeys(.2);
        var moved = vm.Draft.Animation!.Curves.Single(c => c.Property == position).Keys[1];
        Assert.Equal(.7, moved.Time, 7);
        Assert.Equal(key with { Time = moved.Time }, moved);
        vm.DeleteSelection();
        Assert.All(vm.Draft.Animation!.Curves, c => Assert.Single(c.Keys));
        vm.Undo();
        vm.Undo();
        Assert.Same(beforeMove, vm.Draft);
        vm.Undo();
        Assert.All(vm.Draft.Animation!.Curves, c => Assert.Single(c.Keys));
        vm.PreviewTime = .4;
        vm.KeyBackCommand.Execute(null);
        Assert.Equal(.2, vm.PreviewTime, 7);
        vm.FrameForwardCommand.Execute(null);
        Assert.Equal(7d / 30, vm.PreviewTime, 7);
        vm.FrameBackCommand.Execute(null);
        Assert.Equal(.2, vm.PreviewTime, 7);
        vm.PreviewTime = 0;
        vm.KeyForwardCommand.Execute(null);
        Assert.Equal(.1, vm.PreviewTime, 7);
    }

    [AvaloniaFact]
    public async Task ActionCanvasRecordsAnIkDragAndDopesheetSupportsMarqueeAndCancel()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        var view = new RigActionView { DataContext = vm };
        var window = new Window { Width = 1130, Height = 730, Content = view };
        try
        {
            window.Show();
            vm.Recording = true;
            vm.PreviewTime = .2;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var handles = view.FindControl<RigActionHandles>("MotionHandles")!;
            var ik = Assert.Single(vm.Binding!.Asset.Constraints);
            Point At(Vector2 v) => handles.TranslatePoint(vm.ActionHandles(handles.Bounds.Size)!.Matrix.Transform(new(v.X, v.Y)), window)!.Value;
            var initial = At(ik.Target);
            var moved = initial + new Vector(-32, 12);
            window.MouseDown(initial, MouseButton.Middle);
            window.MouseMove(moved);
            window.MouseUp(moved, MouseButton.Middle);
            Assert.Equal(moved, At(ik.Target));
            Assert.Empty(vm.Draft.Animation!.Curves);
            Assert.False(vm.CanUndo);
            var start = At(ik.Target);
            var end = At(new(211, 106));
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            Assert.False(vm.CanUndo);
            window.MouseUp(end, MouseButton.Left);
            var channel = Assert.Single(vm.Draft.Animation!.Curves);
            Assert.Equal(RigChannels.Target(ik.Id), channel.Property);
            Assert.Equal(211, Assert.Single(channel.Keys).Vector.X, 4);
            window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            Assert.Equal(initial, At(ik.Target));
            vm.PreviewTime = .4;
            vm.KeyY = 104;
            vm.Recording = false;
            var sheet = view.FindControl<RigActionTimeline>("Sheet")!;
            using var capture = window.CaptureRenderedFrame();
            Assert.NotNull(capture);
            Point Mark(double fraction, double y) =>
                sheet.TranslatePoint(new(sheet.HeaderWidth + 6 + fraction * (sheet.Bounds.Width - sheet.HeaderWidth - 12), y), window)!.Value;
            var a = Mark(.05, 26);
            var b = Mark(.44, 46);
            window.MouseDown(a, MouseButton.Left);
            window.MouseMove(b);
            window.MouseUp(b, MouseButton.Left);
            Assert.Equal(2, vm.SelectedKeys.Count);
            var original = vm.Draft;
            a = Mark(.2, 36);
            b = Mark(.3, 36);
            window.MouseDown(a, MouseButton.Left);
            window.MouseMove(b);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(b, MouseButton.Left);
            Assert.Same(original, vm.Draft);
            window.MouseDown(a, MouseButton.Left);
            window.MouseMove(b);
            window.MouseUp(b, MouseButton.Left);
            Assert.Equal(.3, vm.Draft.Animation!.Curves[0].Keys[0].Time, 5);
            Assert.Equal(.5, vm.Draft.Animation!.Curves[0].Keys[1].Time, 5);
            vm.Undo();
            Assert.Same(original, vm.Draft);
            vm.ShowCurves = true;
            window.Width = 480;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var compact = window.CaptureRenderedFrame();
            Assert.NotNull(compact);
            Assert.True(handles.Bounds.Width > 0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ClosestHandleWinsBeforeSelectedChannelOrShiftAcrossAllKinds()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        vm.Recording = true;
        var asset = vm.Binding!.Asset;
        var root = asset.Bones[0];
        var child = asset.Bones[1];
        var tip = RigChannels.Rotation(root.Id);
        var origin = RigChannels.Position(child.Id);
        var target = RigChannels.Target(Assert.Single(asset.Constraints).Id);
        var x = root.Length;
        var handles = vm.ActionHandles(new(328, 188))! with
        {
            Matrix = Matrix.Identity,
            Frame = new(new() { [root.Id] = new(default, 0), [child.Id] = new(new(x + 4, 0), 0) },
                new() { [target] = new(x + 6, 0) }, [])
        };
        Assert.Equal(tip, handles.Hit(new(x, 0), target));
        Assert.Equal(tip, handles.Hit(new(x, 0), origin, includeOrigins: true, preferOrigins: true));
        Assert.Equal(origin, handles.Hit(new(x + 4, 0), target, includeOrigins: true));
        Assert.Equal(target, handles.Hit(new(x + 6, 0), origin, includeOrigins: true));
        Assert.Equal(origin, handles.Hit(new(x + 2, 0), origin, includeOrigins: true));
        Assert.Equal(tip, handles.Hit(new(x + 2, 0), tip, includeOrigins: true));
        Assert.Equal(origin, handles.Hit(new(x + 2, 0), tip, includeOrigins: true, preferOrigins: true));
        Assert.Equal(tip, handles.Hit(new(x + 3, 0), tip));
        Assert.Null(handles.Hit(new(x, 12), tip, includeOrigins: true));
    }

    [AvaloniaFact]
    public async Task TangentFieldsUseTheCubicSegmentOnEachSideOfTheSelectedKeyPerAxis()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        vm.SelectChannel(RigChannels.Position(vm.Binding!.Asset.Bones[0].Id));
        vm.InterpolationIndex = (int)InterpolationKind.Cubic;
        vm.InterpolationYIndex = (int)InterpolationKind.Step;
        vm.SetKey();
        Assert.False(vm.CanInSlope);
        Assert.False(vm.CanInSlopeY);
        vm.PreviewTime = .4;
        vm.InterpolationIndex = (int)InterpolationKind.Linear;
        vm.InterpolationYIndex = (int)InterpolationKind.Cubic;
        vm.SetKey();
        vm.PreviewTime = .8;
        vm.SetKey();
        Assert.False(vm.CanInSlope);
        Assert.True(vm.CanInSlopeY);
        vm.PreviewTime = .4;
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var view = Assert.Single(studio.Window.GetVisualDescendants().OfType<RigActionView>());
        bool Enabled(string field) => view.FindControl<ScalarEditor>(field)!.IsEnabled;
        Assert.True(Enabled("TangentX"));
        Assert.False(Enabled("TangentY"));
        Assert.False(Enabled("OutTangentX"));
        Assert.True(Enabled("OutTangentY"));
        vm.InterpolationIndex = (int)InterpolationKind.Cubic;
        vm.InterpolationYIndex = (int)InterpolationKind.Smooth;
        Assert.True(Enabled("TangentX"));
        Assert.False(Enabled("TangentY"));
        Assert.True(Enabled("OutTangentX"));
        Assert.False(Enabled("OutTangentY"));
    }

    [AvaloniaFact]
    public async Task SplitterTracksSheetAndInspectorAxesAfterResizeZoomAndPan()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        vm.SelectChannel(RigChannels.Position(vm.Binding!.Asset.Bones[0].Id));
        vm.SnapToFrames = false;
        vm.PreviewTime = .5;
        vm.SetKey();
        var view = new RigActionView { DataContext = vm };
        var window = new Window { Width = 1120, Height = 645, Content = view };
        try
        {
            window.Show();
            var split = view.FindControl<GridSplitter>("ChannelDivider")!;
            var sheet = view.FindControl<RigActionTimeline>("Sheet")!;
            var vector = view.FindControl<VectorEditor>("MotionVector")!;
            void Align()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var capture = window.CaptureRenderedFrame();
                Assert.NotNull(capture);
                Assert.Equal(split.TranslatePoint(new(split.Bounds.Width / 2, 0), sheet)!.Value.X, sheet.HeaderWidth, 3);
                var fields = vector.Children.OfType<TextBox>().ToArray();
                foreach (var (suffix, index) in new[] { ("X", 0), ("Y", 1) })
                {
                    var interpolation = view.FindControl<ComboBox>("Interpolation" + suffix)!;
                    var tangent = view.FindControl<ScalarEditor>("Tangent" + suffix)!.Children.OfType<TextBox>().Single();
                    Assert.InRange(Math.Abs(interpolation.TranslatePoint(default, fields[index])!.Value.X), 0, 1);
                    Assert.InRange(Math.Abs(tangent.TranslatePoint(default, fields[index])!.Value.X), 0, 1);
                }
            }
            Align();
            var initial = sheet.HeaderWidth;
            var origin = split.TranslatePoint(new(split.Bounds.Width / 2, 15), window)!.Value;
            var end = origin + new Vector(48, 0);
            window.MouseDown(origin, MouseButton.Left);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Left);
            Align();
            Assert.True(sheet.HeaderWidth > initial + 30);
            window.Width = 510;
            Align();
            Assert.InRange(sheet.HeaderWidth, 104, sheet.Bounds.Width * .5 + 2);
            var channels = view.FindControl<ListBox>("MotionChannels")!;
            Assert.Equal(0, channels.Bounds.Height % sheet.RowHeight, 3);
            var target = sheet.TranslatePoint(new((sheet.Bounds.Width + sheet.HeaderWidth) / 2, 10), window)!.Value;
            foreach (var curves in new[] { false, true })
            {
                vm.ShowCurves = curves;
                sheet.Fit();
                Align();
                window.MouseWheel(target, new(0, 1));
                window.MouseDown(target, MouseButton.Left);
                window.MouseUp(target, MouseButton.Left);
                Assert.Equal(.5, vm.PreviewTime, 5);
                window.MouseWheel(target, new(-1, 0));
                window.MouseDown(target, MouseButton.Left);
                window.MouseUp(target, MouseButton.Left);
                Assert.Equal(.5 + .1 / 1.2, vm.PreviewTime, 5);
                var before = vm.PreviewTime;
                var pan = target + new Vector((sheet.Bounds.Width - sheet.HeaderWidth - 12) / 10, 0);
                window.MouseDown(target, MouseButton.Middle);
                window.MouseMove(pan);
                window.MouseUp(pan, MouseButton.Middle);
                Assert.Equal(before, vm.PreviewTime);
                window.MouseDown(target, MouseButton.Left);
                window.MouseUp(target, MouseButton.Left);
                Assert.Equal(.5, vm.PreviewTime, 5);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task InspectorDragStagesARecordedNumberUntilReleaseAndEscapeRestoresTheSample()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        var window = studio.Window;
        vm.SelectChannel(RigChannels.Rotation(vm.Binding!.Asset.Bones[0].Id));
        vm.Recording = true;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var editor = Assert.Single(window.GetVisualDescendants().OfType<RigActionView>());
        var value = editor.FindControl<ScalarEditor>("MotionValue")!;
        var handle = value.Drag;
        var start = handle.TranslatePoint(new(8, 9), window)!.Value;
        var end = start + new Vector(15, 0);
        var original = vm.Draft;
        foreach (var cancel in new[] { true, false })
        {
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(5, 0));
            window.MouseMove(end);
            Assert.Equal(.15, vm.KeyX, 6);
            Assert.Same(original, vm.Draft);
            if (cancel)
            {
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            }
            window.MouseUp(end, MouseButton.Left);
            Assert.Equal(cancel ? 0 : .15, vm.KeyX, 6);
            Assert.Equal(!cancel, vm.CanUndo);
        }
        Assert.Equal(.15, Assert.Single(Assert.Single(vm.Draft.Animation!.Curves).Keys).Value, 6);
        var recorded = vm.Draft;
        var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        window.KeyPress(Key.Z, primary, PhysicalKey.Z, null);
        window.KeyRelease(Key.Z, primary, PhysicalKey.Z, null);
        Assert.Same(original, vm.Draft);
        window.KeyPress(Key.Z, primary | RawInputModifiers.Shift, PhysicalKey.Z, null);
        window.KeyRelease(Key.Z, primary | RawInputModifiers.Shift, PhysicalKey.Z, null);
        Assert.Same(recorded, vm.Draft);
    }

    [AvaloniaFact]
    public async Task InsertingAnXKeyRetainsTheCubicYCurveAtEveryFrame()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        vm.SelectChannel(RigChannels.Position(vm.Binding!.Asset.Bones[0].Id));
        vm.InterpolationYIndex = (int)InterpolationKind.Cubic;
        vm.OutSlopeY = 24;
        vm.SetKey();
        vm.PreviewTime = 1;
        vm.KeyY = -7;
        vm.InSlopeY = 3;
        vm.SetKey();
        var original = Assert.Single(vm.Draft.Animation!.Curves);
        Assert.Equal(InterpolationKind.Cubic, original.Keys[0].InterpolationY);
        vm.PreviewTime = .4;
        vm.KeyX = 99;
        vm.SetKey();
        var split = Assert.Single(vm.Draft.Animation!.Curves);
        Assert.Equal(3, split.Keys.Length);
        Assert.Equal(99, split.Keys[1].Vector.X);
        for (var frame = 0; frame <= 30; frame++)
        {
            Assert.Equal(original.EvaluateVector(frame / 30d).Y, split.EvaluateVector(frame / 30d).Y, 8);
        }
    }

    [AvaloniaFact]
    public void CompactFieldsDragFromTheOriginalDoubleAndDoNotCommitOnFocus()
    {
        const double START = 1.234567891234;
        var vector = new VectorEditor { Compact = true, X = START, Y = START };
        var scalar = new ScalarEditor { Value = START, Step = .25 };
        var panel = new StackPanel { Children = { vector, scalar } };
        var window = new Window { Width = 450, Height = 160, Content = panel };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            vector.XLabel.Input.Focus();
            scalar.Focus();
            var handle = scalar.Drag;
            handle.Input.Focus();
            Assert.Equal(START, vector.X);
            Assert.Equal(START, scalar.Value);
            foreach (var label in new Control[] { vector.XLabel, handle.Input })
            {
                var start = label.TranslatePoint(new(6, 8), window)!.Value;
                var end = start + new Vector(4, 0);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end);
                window.MouseUp(end, MouseButton.Left);
            }
            Assert.Equal(START + 4, vector.X, 12);
            Assert.Equal(START, vector.Y);
            Assert.Equal(START + 1, scalar.Value, 12);
        }
        finally
        {
            window.Close();
        }
    }

    public void Dispose() => folder.Delete(true);
}
