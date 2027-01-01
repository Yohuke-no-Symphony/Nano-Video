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
    public async Task GraphPicksDriveExclusiveInspectorSectionsAndTheStateList()
    {
        await using var app = Open();
        var vm = await Controller(app);
        var window = app.Studio.Window;
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigAnimatorWindow>());
        var state = view.FindControl<InspectorSection>("StateSection")!;
        var layer = view.FindControl<InspectorSection>("LayerSection")!;
        var edge = view.FindControl<DeferredPanel>("TransitionPanel")!;
        var rows = view.FindControl<ListBox>("MotionStates")!;
        var graph = view.FindControl<RigStateGraph>("StateGraph")!;
        vm.AddState();
        vm.StateName = "Return";
        vm.AddTransition();
        vm.SelectLayer();
        window.UpdateLayout();
        graph.Fit();
        void Pick(double x, double y)
        {
            var local = new Point(x, y) * vm.GraphZoom + new Point(vm.GraphX, vm.GraphY);
            var target = graph.TranslatePoint(local, window)!.Value;
            window.MouseMove(target);
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        Assert.True(layer.IsVisible);
        Assert.False(state.IsVisible);
        Assert.Equal(-1, rows.SelectedIndex);
        Pick(280, 24);
        Assert.True(state.IsVisible);
        Assert.False(layer.IsVisible);
        Assert.Equal(0, rows.SelectedIndex);
        var title = state.Title;
        state.IsExpanded = false;
        Pick(280, 124);
        Assert.Equal(1, rows.SelectedIndex);
        Assert.True(state.IsExpanded);
        Assert.NotEqual(title, state.Title);
        Assert.Contains("Return", state.Title);
        Assert.False(edge.Active);
        vm.SelectEdge(0);
        Assert.True(edge.Active);
        Assert.False(state.IsVisible);
        Assert.Equal(-1, rows.SelectedIndex);
        Pick(160, 176);
        Assert.True(layer.IsVisible);
        Assert.False(state.IsVisible);
        Assert.False(edge.Active);
        Assert.Equal(-1, vm.SelectedEdgeIndex);
    }

    [AvaloniaFact]
    public async Task CreateBlendFromGraphUsesOneUndoAndNavigatesChildrenAndSamplePlane()
    {
        await using var app = Open();
        var vm = await Controller(app);
        var window = app.Studio.Window;
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigAnimatorWindow>());
        var tabs = view.FindControl<TabControl>("SidebarTabs")!;
        Assert.Contains("workbenchTabs", tabs.Classes);
        var entry = vm.Layer!.InitialState;
        var add = view.FindControl<Button>("AddMotionState")!;
        var menu = Assert.IsType<MenuFlyout>(add.Flyout);
        menu.ShowAt(add);
        Dispatcher.UIThread.RunJobs();
        var create = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == "Animator.NewBlend");
        menu.Hide();
        create.Command!.Execute(null);
        Assert.Equal(2, vm.Layer.States.Length);
        Assert.Equal(entry, vm.Layer.InitialState);
        var tree = Assert.IsType<RigBlendTree>(vm.State!.BlendTree);
        Assert.Equal(Assert.Single(vm.Parameters).Id, tree.ParameterX);
        Assert.False(vm.CanRemoveParameter);
        Assert.True(vm.IsState);
        Assert.Empty(view.GetVisualDescendants().OfType<RigBlendGraph>());
        vm.Undo();
        Assert.Empty(vm.Parameters);
        Assert.Single(vm.Layer.States);
        vm.Redo();
        vm.SelectNode(1);
        vm.OpenNode();
        window.UpdateLayout();
        var graph = Assert.Single(view.GetVisualDescendants().OfType<RigBlendGraph>());
        Assert.True(graph.IsEffectivelyVisible);
        Assert.Equal(2, graph.Count);
        tabs.SelectedIndex = 1;
        vm.ParameterName = "Speed";
        vm.PreviewNumber = .35;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        T Field<T>(string name) where T : Control =>
            view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        Assert.Equal(0, Field<ListBox>("ParameterList").SelectedIndex);
        Assert.Equal(0, Field<ListBox>("BlendChildren").SelectedIndex);
        Assert.Equal("Speed", Field<ComboBox>("BlendAxisX").SelectedItem);
        Assert.Equal(vm.ChildMotion, Field<ComboBox>("BlendMotion").SelectedIndex);
        vm.ShowSamples = true;
        Assert.False(graph.IsEffectivelyVisible);
        vm.BlendMode = (int)RigBlendMode.Direct;
        Assert.True(graph.IsEffectivelyVisible);
        vm.AddBlendChild();
        Assert.Equal(3, graph.Count);
        Assert.True(vm.ChildIsTree);
        vm.NestBlend();
        Assert.True(vm.InBlend);
        Assert.Equal(2, graph.Count);
        vm.ParentBlend();
        Assert.Equal(2, vm.ChildIndex);
        vm.ParentBlend();
        Assert.True(vm.IsState);
        Assert.False(graph.IsEffectivelyVisible);
        vm.SelectNode(0);
        var original = vm.State!;
        vm.CreateBlend();
        Assert.Equal(original.Id, vm.State!.Id);
        Assert.Equal(original.AnimationId, vm.Blend!.Children[0].AnimationId);
        Assert.Single(vm.Parameters);
        tabs.SelectedIndex = 1;
        var parameters = Assert.IsType<MenuFlyout>(view.FindControl<Button>("AddParameter")!.Flyout);
        Assert.Equal(vm.ParameterKinds, parameters.Items.OfType<MenuItem>().Select(i => i.Header));
        parameters.Items.OfType<MenuItem>().ElementAt((int)RigParameterKind.Trigger).Command!.Execute(null);
        Assert.True(vm.Trigger);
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
        var masks = doc.Resources.Where(r => r.Id == first || r.Id == second).ToArray();
        Assert.Equal(2, masks.Length);
        Assert.All(masks, mask => Assert.True(File.Exists(Path.Combine(app.Studio.File!.DirectoryPath, mask.Path))));
        Assert.Single(masks.Select(r => Path.GetDirectoryName(r.Path)).Distinct());
        vm.ShowMask = false;
        await app.Studio.ResourceCommandAsync("Open", second);
        Assert.True(vm.IsLayer && vm.ShowMask);
        Assert.Equal(second, vm.Mask?.Id);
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
        vm.SelectLayer();
        window.UpdateLayout();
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
        var start = Screen(first);
        var end = start + new Vector(8, 5);
        window.MouseDown(start, MouseButton.Middle);
        window.MouseMove(end);
        window.MouseUp(end, MouseButton.Middle);
        Assert.Equal(end.X, Screen(first).X, 5);
        Assert.Equal(end.Y, Screen(first).Y, 5);
        Assert.Same(draft, vm.Draft);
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
        vm.SelectNode(0);
        window.UpdateLayout();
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
    public async Task LayerMenuCreatesAndCopiesMasksWhileReferenceFieldsEditOnlyTheDraft()
    {
        await using var app = Open();
        var vm = await Controller(app);
        var studio = app.Studio;
        var window = studio.Window;
        var view = Assert.Single(window.GetVisualDescendants().OfType<RigAnimatorWindow>());
        var tree = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        var trigger = Assert.Single(view.GetVisualDescendants().OfType<Button>(), b => b.Name == "RigLayerMenu");
        var menu = Assert.IsType<MenuFlyout>(trigger.Flyout);
        MenuItem Item(string key) => Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == key);
        var create = Item("Animator.NewMask");
        var copy = Item("Animator.MaskCopy");
        Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), item => item.Name == "RigAnimator.NewAction");
        Assert.False(copy.IsEnabled);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), b =>
            b.Command == vm.NewMaskCommand || b.Command == vm.CopyMaskCommand || b.Command == vm.EditActionCommand);
        var mask = Assert.IsType<AssetReferencePicker>(view.FindControl<InspectorRow>("MaskField")!.Editor);
        var motion = Assert.IsType<AssetReferencePicker>(view.FindControl<InspectorRow>("MotionField")!.Editor);
        Assert.Equal(tree.Model.Find(vm.State!.AnimationId)!.Name, motion.FindControl<TextBlock>("Caption")!.Text);
        var weights = view.FindControl<InspectorSection>("MaskSection")!;
        menu.ShowAt(trigger);
        create.Command!.Execute(null);
        menu.Hide();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var first = vm.Mask!.Id;
        Assert.True(vm.ShowMask);
        Assert.Equal(1, vm.MaskIndex);
        Assert.Equal(vm.MaskNames.Length, mask.Picker.ItemCount);
        Assert.Equal(vm.MaskIndex, mask.Picker.SelectedIndex);
        var choices = vm.MaskNames;
        Assert.Empty(weights.GetVisualDescendants().OfType<Slider>());
        weights.IsExpanded = true;
        window.UpdateLayout();
        Assert.Single(weights.GetVisualDescendants().OfType<Slider>()).Value = .4;
        Assert.Equal(.4, vm.MaskWeight);
        Assert.Same(choices, vm.MaskNames);
        Assert.Equal(vm.MaskIndex, mask.Picker.SelectedIndex);
        menu.ShowAt(trigger);
        Assert.True(copy.IsEnabled);
        copy.Command!.Execute(null);
        menu.Hide();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var second = vm.Mask!.Id;
        Assert.NotEqual(first, second);
        Assert.Equal(.4, vm.MaskWeight);
        var document = studio.Document;
        DragDropEffects Drop(AssetReferencePicker field, AssetTreeRow row)
        {
            using var data = new DataTransfer();
            data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
            var args = new DragEventArgs(DragDrop.DropEvent, data, field, new(3, 3), KeyModifiers.None);
            field.RaiseEvent(args);
            return args.DragEffects;
        }
        var original = tree.Model.Find(first)!;
        Assert.Equal(DragDropEffects.None, Drop(motion, original));
        Assert.Equal(DragDropEffects.None, Drop(mask, new AssetTreeRow(first, original.Name, null)));
        Assert.Equal(DragDropEffects.None, Drop(mask, tree.Model.Find(vm.State!.AnimationId)!));
        Assert.Equal(second, vm.Layer!.MaskId);
        Assert.Equal(DragDropEffects.Copy, Drop(mask, original));
        Assert.Equal(first, vm.Layer!.MaskId);
        vm.Undo();
        Assert.Equal(second, vm.Layer!.MaskId);
        Assert.Equal(vm.MaskIndex, mask.Picker.SelectedIndex);
        mask.Picker.SelectedIndex = 0;
        Assert.Null(vm.Layer!.MaskId);
        Assert.False(weights.IsVisible);
        vm.Undo();
        Assert.Equal(second, vm.Layer!.MaskId);
        Assert.Same(document, studio.Document);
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
        vm.OpenNode();
        vm.BlendMode = (int)RigBlendMode.FreeformCartesian2D;
        var draft = vm.Draft;
        try
        {
            foreach (var locale in new[] { "en-US", "ja-JP", "zh-CN" })
            {
                UiLanguage.Use(locale);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var modes = view.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "BlendModes");
                var children = view.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "BlendChildren");
                Assert.True(DragDrop.GetAllowDrop(children));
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
