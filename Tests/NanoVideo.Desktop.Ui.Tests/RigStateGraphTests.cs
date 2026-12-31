using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigStateGraphTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-graph-ui-");

    private McpStudioFixture Open() => new(existing: RigEditorFixture.Create(root.FullName));

    private static async Task<RigAnimatorViewModel> Controller(McpStudioFixture app)
    {
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Id);
        var editor = Assert.Single(studio.MotionEditors).Value;
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        return editor;
    }

    [AvaloniaFact]
    public async Task NestedGroupPreservesEndpointsCopiesUnderNewIdsAndRestoresNavigation()
    {
        await using var app = Open();
        var vm = await Controller(app);
        vm.Duration = 4;
        var first = vm.State!.Id;
        vm.AddState();
        var second = vm.State!.Id;
        vm.AddState();
        var last = vm.State!.Id;
        vm.PreviewTime = 1;
        vm.Connect(first, second);
        vm.PreviewTime = 2;
        vm.Connect(second, last);
        vm.GroupNodes([first, second]);
        Assert.True(vm.CanSave, vm.Status);
        Assert.Equal(second, Assert.Single(vm.Layer!.Transitions).SourceStateId);
        var group = vm.State!.Id;
        vm.OpenNode();
        Assert.Equal([group], vm.MachinePath);
        Assert.Single(vm.Layer.Transitions);
        vm.PreviewTime = 1.5;
        Assert.Equal([group, second], vm.Live!.Path);
        var snapshot = RigAnimatorState.Capture(vm);
        vm.ParentMachine();
        vm.CopyNodes([group]);
        vm.PasteNodes();
        var copy = vm.State!;
        Assert.NotEqual(group, copy.Id);
        var child = copy.SubMachine!;
        Assert.NotEqual(first, child.InitialState);
        Assert.Equal(child.InitialState, Assert.Single(child.Transitions).From);
        vm.Undo();
        RigAnimatorState.Restore(vm, snapshot);
        Assert.Equal([group], vm.MachinePath);
        vm.ParentMachine();
        vm.Ungroup();
        Assert.Equal(first, vm.Layer.InitialState);
        Assert.Equal(second, vm.Layer.Transitions[1].From);
        Assert.True(vm.CanSave, vm.Status);
    }

    [AvaloniaFact]
    public async Task ConditionalBlendParametersMasksAndHistoryRoundTripInTheWorkbench()
    {
        await using var app = Open();
        var vm = await Controller(app);
        Assert.Equal(Enum.GetValues<RigBlendMode>().Length, vm.BlendModes.Length);
        Assert.Equal(Enum.GetValues<RigParameterKind>().Length, vm.ParameterKinds.Length);
        Assert.DoesNotContain(nameof(RigBlendMode.FreeformCartesian2D), vm.BlendModes);
        Assert.All(vm.BlendModes, label => Assert.DoesNotContain("Animator.", label));
        Assert.All(vm.ParameterKinds, label => Assert.DoesNotContain("Animator.", label));
        vm.AddParameter();
        vm.ParameterName = "Speed";
        vm.AddParameter();
        vm.ParameterName = "Height";
        vm.LayerMode = (int)RigLayerMode.Conditional;
        vm.CreateBlend();
        vm.BlendMode = (int)RigBlendMode.FreeformCartesian2D;
        vm.AddChild();
        vm.MovePoint(new(0, 1));
        vm.PreviewPoint(new(.5, .3));
        Assert.Equal(1, vm.Weights.Sum(), 8);
        Assert.Equal(0, vm.DefaultNumber);
        vm.NestBlend();
        Assert.True(vm.InBlend);
        vm.ChildIndex = 1;
        vm.Threshold = 0;
        Assert.False(vm.CanSave);
        vm.Undo();
        Assert.True(vm.CanSave, vm.Status);
        vm.ParentBlend();
        var entry = vm.State!.Id;
        vm.AddState();
        var target = vm.State!.Id;
        vm.AddParameter();
        vm.ParameterKind = (int)RigParameterKind.Trigger;
        vm.Connect(entry, target);
        vm.HasExit = false;
        vm.AddCondition();
        Assert.False(vm.CanRemoveParameter);
        vm.Pulse();
        vm.PreviewTime = .5;
        Assert.Equal(target, vm.Live!.Path.Last());
        vm.ResetPreview();
        Assert.Equal(entry, vm.Live!.Path.Last());
        vm.NewMask();
        Assert.True(vm.HasMask, vm.Status);
        var first = vm.Mask!.Id;
        vm.BeginGesture();
        vm.MaskWeight = .5;
        vm.MaskWeight = .75;
        vm.EndGesture(true);
        Assert.Equal(.75, vm.MaskWeight);
        vm.Undo();
        Assert.Equal(1, vm.MaskWeight);
        vm.Redo();
        vm.CopyMask();
        var second = vm.Mask!.Id;
        Assert.NotEqual(first, second);
        vm.InvertMask();
        vm.Save();
        Assert.False(vm.Dirty, vm.Status);
        var doc = app.Studio.Document;
        Assert.Equal(.75, Assert.Single(RigResources.Get<RigMask>(doc, first).Bones).Value);
        Assert.Equal(.25, Assert.Single(RigResources.Get<RigMask>(doc, second).Bones).Value);
        var asset = RigResources.Get<RigAnimator>(doc, vm.Draft.Id);
        Assert.Single(asset.Layers[0].Transitions[0].Conditions);
        Assert.NotNull(asset.Layers[0].States[0].BlendTree!.Children[2].BlendTree);
        Assert.Equal(second, asset.Layers[0].MaskId);
    }

    [AvaloniaFact]
    public async Task LayerKeyboardOrderGraphDragUndoAndCompactFieldUseRealViews()
    {
        await using var app = Open();
        var vm = await Controller(app);
        var window = app.Studio.Window;
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigAnimatorWindow>());
        var list = view.FindControl<EditableList>("MotionLayers")!;
        list.AddCommand!.Execute(null);
        var id = vm.Layer!.Id;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var rows = list.FindControl<ReorderList>("Rows")!;
        Assert.Equal(1, rows.SelectedIndex);
        Assert.True(rows.ContainerFromIndex(1)!.Focus());
        window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
        window.KeyRelease(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
        Assert.Equal(id, vm.Draft.Controller!.Layers[0].Id);
        vm.Undo();
        Assert.Equal(id, vm.Draft.Controller!.Layers[1].Id);
        vm.AddState();
        var graph = view.FindControl<RigStateGraph>("StateGraph")!;
        window.RequestedThemeVariant = ThemeVariant.Light;
        window.UpdateLayout();
        var light = new WorkbenchPalette(graph).Accent.ToString();
        window.RequestedThemeVariant = ThemeVariant.Dark;
        window.UpdateLayout();
        Assert.NotEqual(light, new WorkbenchPalette(graph).Accent.ToString());
        graph.Fit();
        void Drag(Point a, Point b)
        {
            Point Screen(Point p) => graph.TranslatePoint(p * vm.GraphZoom + new Point(vm.GraphX, vm.GraphY), window)!.Value;
            window.MouseDown(Screen(a), MouseButton.Left);
            window.MouseMove(Screen(b));
            window.MouseUp(Screen(b), MouseButton.Left);
        }
        Drag(new(255, 124), new(275, 144));
        Assert.Equal(new Vector2(220, 120), vm.State!.Position);
        vm.Undo();
        Assert.Null(vm.State!.Position);
        Drag(new(360, 24), new(320, 44));
        Assert.Empty(vm.Layer!.Transitions);
        Assert.Equal(new Vector2(160, 20), vm.Layer.States[0].Position);
        vm.Undo();
        Assert.Null(vm.Layer!.States[0].Position);
        var field = view.FindControl<ScalarEditor>("MotionWeight")!;
        var input = Assert.Single(field.GetVisualDescendants().OfType<TextBox>());
        vm.Weight = 1d / 3;
        input.Focus();
        input.Text = "NaN";
        Assert.True(graph.Focus());
        Assert.Equal(1d / 3, vm.Weight);
    }

    [AvaloniaFact]
    public async Task GraphMenuConnectsTheClickedSourceToTheNextTargetAndCancelsWithoutEdits()
    {
        await using var app = Open();
        var vm = await Controller(app);
        var window = app.Studio.Window;
        var graph = window.GetVisualDescendants().OfType<RigStateGraph>().Single();
        var first = new Point(280, 24);
        var second = new Point(280, 124);
        var entry = new Point(62, 24);
        var any = new Point(62, 124);
        var exit = new Point(62, 224);
        Point Screen(Point p) => graph.TranslatePoint(p * vm.GraphZoom + new Point(vm.GraphX, vm.GraphY), window)!.Value;
        void Click(Point point, MouseButton button = MouseButton.Left)
        {
            window.MouseMove(point);
            window.MouseDown(point, button);
            window.MouseUp(point, button);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        void Begin(Point source, string key = "RigAnimator.MakeTransition")
        {
            Click(Screen(source), MouseButton.Right);
            var menu = Assert.Single(window.GetVisualDescendants().OfType<ContextMenu>());
            var item = Assert.Single(menu.Items.OfType<MenuItem>(), i => Equals(i.Header, UiLanguage.Get(key)));
            Assert.True(item.IsEffectivelyEnabled);
            Click(item.TranslatePoint(new Rect(item.Bounds.Size).Center, window)!.Value);
            Assert.False(menu.IsOpen);
            Assert.True(graph.IsFocused);
        }

        graph.Fit();
        Begin(first);
        Click(Screen(first));
        var loop = Assert.Single(vm.Layer!.Transitions);
        Assert.Equal(vm.State!.Id, loop.From);
        Assert.Equal(loop.From, loop.To);
        Assert.True(loop.CanTransitionToSelf);
        vm.Undo();
        vm.AddState();
        var states = vm.Layer!.States;
        var draft = vm.Draft;
        Begin(first);
        Assert.Same(draft, vm.Draft);
        window.MouseMove(Screen(second));
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Click(Screen(second));
        Assert.Same(draft, vm.Draft);
        Assert.Equal(states[1].Id, vm.State!.Id);

        Begin(first);
        Click(Screen(new(160, 175)));
        Click(Screen(second));
        Assert.Same(draft, vm.Draft);
        Begin(first);
        Click(Screen(second), MouseButton.Right);
        Assert.Empty(window.GetVisualDescendants().OfType<ContextMenu>());
        Assert.Same(draft, vm.Draft);
        Begin(entry, "RigAnimator.ChooseEntry");
        Click(Screen(exit));
        Assert.Same(draft, vm.Draft);

        Begin(first);
        Click(Screen(second));
        var edge = Assert.Single(vm.Layer!.Transitions);
        Assert.Equal(states[0].Id, edge.From);
        Assert.Equal(states[1].Id, edge.To);
        Assert.True(vm.IsEdge);
        vm.Undo();
        Assert.Empty(vm.Layer!.Transitions);

        Begin(entry, "RigAnimator.ChooseEntry");
        Click(Screen(second));
        Assert.Equal(states[1].Id, vm.Layer!.InitialState);
        Assert.Empty(vm.Layer.Transitions);
        vm.Undo();
        Assert.Equal(states[0].Id, vm.Layer!.InitialState);
        Begin(any);
        Click(Screen(first));
        var global = Assert.Single(vm.Layer!.Transitions);
        Assert.Equal(Guid.Empty, global.From);
        Assert.Equal(states[0].Id, global.To);
        vm.Undo();
        Begin(second);
        Click(Screen(exit));
        var leave = Assert.Single(vm.Layer!.Transitions);
        Assert.Equal(states[1].Id, leave.From);
        Assert.Equal(Guid.Empty, leave.To);
        vm.Undo();

        Begin(second);
        vm.AddLayer();
        Click(Screen(first));
        Assert.Empty(vm.Layer!.Transitions);
    }

    [AvaloniaFact]
    public async Task MotionReferenceDropPreservesStateIdsAndUsesTheRoundedRowAsTarget()
    {
        await using var app = Open();
        var vm = await Controller(app);
        var studio = app.Studio;
        var initial = vm.State!;
        await studio.ResourceCommandAsync("NewRigAnimation", vm.Draft.RigId);
        var action = studio.Document.Resources.Single(r => r.Extension == ".nvanim" && r.Id != initial.AnimationId);
        await studio.ResourceCommandAsync("Open", vm.Draft.Id);
        var window = studio.Window;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigAnimatorWindow>());
        var list = view.FindControl<ListBox>("MotionStates")!;
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
        row.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var chrome = row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_RowChrome");
        Assert.True(row.IsSelected);
        Assert.Equal(new CornerRadius(5), chrome.CornerRadius);
        Assert.Equal(new Thickness(1), chrome.BorderThickness);
        Assert.Same(row.BorderBrush, chrome.BorderBrush);
        var point = row.TranslatePoint(new(6, 7), list)!.Value;
        DragDropEffects Drag(Guid id, Point target, bool hover = false)
        {
            using var data = new DataTransfer();
            data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, new AssetTreeRow(id, action.Name, null)));
            var args = new DragEventArgs(hover ? DragDrop.DragOverEvent : DragDrop.DropEvent, data, list, target, KeyModifiers.None);
            list.RaiseEvent(args);
            return args.DragEffects;
        }
        Assert.Equal(DragDropEffects.None, Drag(Guid.NewGuid(), point));
        Assert.Equal(DragDropEffects.Copy, Drag(action.Id, point, true));
        Assert.Contains("referenceDrop", row.Classes);
        Assert.Equal(initial.AnimationId, vm.State!.AnimationId);
        Assert.Equal(DragDropEffects.Copy, Drag(action.Id, point));
        Assert.DoesNotContain("referenceDrop", row.Classes);
        Assert.Equal(initial.Id, vm.State!.Id);
        Assert.Equal(action.Id, vm.State.AnimationId);
        vm.Undo();
        Assert.Equal(initial.AnimationId, vm.State!.AnimationId);
        window.UpdateLayout();
        Assert.Equal(DragDropEffects.Copy, Drag(action.Id, new(10, list.Bounds.Height - 5)));
        Assert.Equal(2, vm.Layer!.States.Length);
        Assert.NotEqual(initial.Id, vm.State!.Id);
        Assert.Equal(action.Id, vm.State.AnimationId);
        vm.Undo();
        Assert.Single(vm.Layer!.States);
    }

    [AvaloniaFact]
    public async Task SharedMaskReloadsExternalWeightsAndRejectsOverwritingConcurrentChanges()
    {
        await using var app = Open();
        var vm = await Controller(app);
        vm.NewMask();
        vm.MaskWeight = .8;
        vm.Save();
        Assert.False(vm.Dirty, vm.Status);
        var id = vm.Mask!.Id;

        void WriteExternal(double value)
        {
            var asset = app.Studio.Document.Resources.Single(r => r.Id == id);
            var mask = new RigMask(id, vm.Draft.RigId) { DefaultWeight = value };
            vm.SaveTogether!([asset with { Source = RigResources.Write(mask, asset.Source) }]);
            vm.Refresh(true);
        }

        WriteExternal(.4);
        Assert.Equal(.4, vm.MaskWeight);
        vm.MaskWeight = .9;
        WriteExternal(.3);
        Assert.False(vm.CanSave);
        vm.Discard();
        Assert.Equal(.3, vm.MaskWeight);
        vm.MaskWeight = .5;
        vm.Save();
        vm.Undo();
        Assert.Equal(.3, vm.MaskWeight);
        Assert.True(vm.CanSave, vm.Status);
    }

    [AvaloniaFact]
    public async Task ChangingLanguageKeepsBlendAndParameterSelectionsWithoutChangingTheDraft()
    {
        var language = UiLanguage.Current;
        await using var app = Open();
        var vm = await Controller(app);
        var window = app.Studio.Window;
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigAnimatorWindow>());
        vm.AddParameter();
        vm.AddParameter();
        vm.ParameterKind = (int)RigParameterKind.Int;
        vm.CreateBlend();
        vm.BlendMode = (int)RigBlendMode.FreeformCartesian2D;
        var draft = vm.Draft;
        try
        {
            foreach (var locale in new[] { "en-US", "ja-JP", "zh-CN" })
            {
                UiLanguage.Use(locale);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var modes = view.FindControl<ComboBox>("BlendModes")!;
                Assert.Equal((int)RigBlendMode.FreeformCartesian2D, modes.SelectedIndex);
                Assert.Equal(vm.BlendModes[vm.BlendMode], modes.SelectedItem);
                var types = view.FindControl<ComboBox>("ParameterKinds")!;
                Assert.Equal((int)RigParameterKind.Int, types.SelectedIndex);
                Assert.Equal(vm.ParameterKinds[vm.ParameterKind], types.SelectedItem);
                Assert.Same(draft, vm.Draft);
            }
        }
        finally
        {
            UiLanguage.Use(language);
        }
    }

    public void Dispose() => root.Delete(true);
}
