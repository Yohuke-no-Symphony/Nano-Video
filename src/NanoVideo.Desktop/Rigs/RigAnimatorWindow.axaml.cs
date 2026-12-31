using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Input;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorWindow : UserControl
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / 30) };
    private readonly Stopwatch elapsed = new();
    private readonly Func<ComboBox, bool, AssetReferencePicker> reference;

    internal RigAnimatorWindow(RigAnimatorViewModel vm, Func<ComboBox, bool, AssetReferencePicker> reference)
    {
        this.reference = reference;
        InitializeComponent();
        ConfigureLayerMenu(vm);
        var addMenu = new MenuFlyout();
        RigState[]? states = null;
        addMenu.Opening += (_, _) => states = vm.Layer?.States;
        foreach (var item in StateGraph.CreationItems(vm, () => states))
        {
            addMenu.Items.Add(item);
        }
        AddMotionState.Flyout = addMenu;
        var parameters = new MenuFlyout();
        foreach (var kind in Enum.GetValues<RigParameterKind>())
        {
            var item = WorkbenchMenu.Item("Variable", "", () => vm.AddParameter(kind));
            UiLanguage.Bind(item, MenuItem.HeaderProperty, "Animator.Parameter." + kind);
            parameters.Items.Add(item);
        }
        AddParameter.Flyout = parameters;
        MotionLayers.Rows.Tapped += (_, _) => vm.SelectLayer();
        var target = vm.SelectionKey;
        vm.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) && target != vm.SelectionKey)
            {
                target = vm.SelectionKey;
                Details.Offset = default;
                if (vm.IsState)
                {
                    StateSection.IsExpanded = true;
                }
                if (vm.IsLayer)
                {
                    LayerSection.IsExpanded = true;
                }
            }
        };
        ConnectReference(MotionField, false);
        ConnectReference(MaskField, true).OpenRequested += () =>
        {
            if (vm.HasMask)
            {
                MaskSection.IsExpanded = true;
                MaskSection.BringIntoView();
            }
        };
        RigEditorLayout.Connect(Split, Sidebar, GraphArea, Details, LeftGrip, Divider);
        Split.DataContextChanged += (_, _) => RestoreColumns();
        Split.SizeChanged += (_, _) => RestoreColumns();
        LeftGrip.DragCompleted += (_, _) => RememberColumns();
        Divider.DragCompleted += (_, _) => RememberColumns();
        EditorListDrop.Attach(MotionStates,
            (row, index) => Model?.CanDropMotion(row.Id, index) == true,
            (row, index) => Model?.DropMotion(row.Id, index));
        EditorListDrop.Attach(MotionLayers.Rows,
            (row, index) => Model?.CanDropMask(row.Id, index) == true,
            (row, index) => Model?.DropMask(row.Id, index));
        MotionLayers.Reordered += (from, to) => Model?.ReorderLayer(from, to);
        Priorities.Reordered += (from, to) => Model?.ReorderEdge(from, to);
        GroupButton.Click += (_, _) => StateGraph.Group();
        FitButton.Click += (_, _) => StateGraph.Fit();
        RigEditorLayout.ConnectGestures(Split, () => Model?.BeginGesture(), commit => Model?.EndGesture(commit));
        MotionTransitions.Tapped += (_, _) => Model?.SelectEdge(MotionTransitions.SelectedIndex);
        Priorities.Tapped += (_, _) => Model?.SelectEdge(Priorities.SelectedIndex);
        MotionStates.Tapped += (_, _) => Model?.SelectNode(MotionStates.SelectedIndex);
        MotionStates.DoubleTapped += (_, e) =>
        {
            if (e.Source is Control source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { IsSelected: true })
            {
                Model?.OpenNode();
            }
        };
        Play.Click += (_, _) =>
        {
            if (timer.IsEnabled)
            {
                timer.Stop();
            }
            else if (DataContext is RigAnimatorViewModel model)
            {
                if (model.PreviewTime >= model.Duration)
                {
                    model.PreviewTime = 0;
                }
                elapsed.Restart();
                timer.Start();
            }
        };
        timer.Tick += (_, _) =>
        {
            if (DataContext is not RigAnimatorViewModel { IsDisposed: false } vm || !IsEffectivelyVisible)
            {
                timer.Stop();
                return;
            }
            vm.PreviewTime += elapsed.Elapsed.TotalSeconds;
            elapsed.Restart();
            if (vm.PreviewTime >= vm.Duration)
            {
                timer.Stop();
            }
        };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        DataContext = vm;
    }

    private RigAnimatorViewModel? Model => DataContext as RigAnimatorViewModel;

    private void ConfigureLayerMenu(RigAnimatorViewModel vm)
    {
        var menu = new InspectorMenu("RigLayerMenu");
        var layer = vm.Layer?.Id;
        void Run(Action action)
        {
            if (!vm.IsDisposed && layer is not null && vm.Layer?.Id == layer)
            {
                action();
            }
        }
        menu.Add("Plus", "Animator.NewMask", () => Run(vm.NewMask));
        var copy = menu.Add("SaveAs", "Animator.MaskCopy", () => Run(vm.CopyMask));
        copy.IsEnabled = vm.HasMask;
        ((MenuFlyout)menu.Trigger.Flyout!).Opening += (_, _) =>
        {
            layer = vm.Layer?.Id;
            copy.IsEnabled = vm.HasMask;
        };
        LayerSection.Configure(UiLanguage.Resource("RigAnimator.Layer"), null, true, menu.Trigger);
    }

    private AssetReferencePicker ConnectReference(InspectorRow row, bool mask)
    {
        var picker = (ComboBox)row.Editor!;
        row.Editor = null;
        var field = reference(picker, mask);
        row.Editor = field;
        return field;
    }

    private void ConnectChildReference(object? sender, EventArgs args) =>
        ConnectReference((InspectorRow)sender!, false);

    private void ConnectMaskSlider(object? sender, EventArgs args)
    {
        var slider = (Slider)sender!;
        slider.AddHandler(PointerPressedEvent, (_, _) => Model?.BeginGesture(), RoutingStrategies.Tunnel);
        slider.AddHandler(PointerReleasedEvent, (_, _) => Model?.EndGesture(true), RoutingStrategies.Tunnel);
        slider.AddHandler(PointerCaptureLostEvent, (_, _) => Model?.EndGesture(false), RoutingStrategies.Tunnel);
    }

    private void ConnectBlendChildren(object? sender, EventArgs args)
    {
        var list = (ListBox)sender!;
        list.DoubleTapped += (_, _) =>
        {
            if (Model is { ChildIsTree: true } vm)
            {
                vm.NestBlend();
            }
        };
        EditorListDrop.Attach(list,
            (row, index) => Model?.CanDropChild(row.Id, index) == true,
            (row, index) => Model?.DropChild(row.Id, index));
    }

    private void RememberColumns()
    {
        if (Split.ColumnDefinitions.Count == 5 && Model is { } vm)
        {
            vm.SidebarWidth = Split.ColumnDefinitions[0].ActualWidth;
            vm.InspectorWidth = Split.ColumnDefinitions[4].ActualWidth;
        }
    }

    private void RestoreColumns()
    {
        if (Split.ColumnDefinitions.Count == 5 && Model is { } vm && Split.Bounds.Width >= 725)
        {
            Split.ColumnDefinitions[0].Width = new(Math.Clamp(vm.SidebarWidth, 144, Split.Bounds.Width * .3));
            Split.ColumnDefinitions[4].Width = new(Math.Clamp(vm.InspectorWidth, 192, Split.Bounds.Width * .4));
        }
    }

    private void SelectItem(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not SelectingItemsControl { DataContext: RigAnimatorViewModel vm, SelectedIndex: >= 0 } list)
        {
            return;
        }
        if (list == LayerMode)
        {
            vm.LayerMode = list.SelectedIndex;
        }
        else if (list == ParameterKinds)
        {
            vm.ParameterKind = list.SelectedIndex;
        }
        else if (list == MotionStates)
        {
            vm.SelectNode(list.SelectedIndex);
        }
        else if (list == MotionTransitions || list == Priorities)
        {
            vm.SelectEdge(list.SelectedIndex);
        }
        else if (list == EntryState)
        {
            vm.InitialStateIndex = list.SelectedIndex;
        }
        else if (list == MaskPicker)
        {
            vm.MaskIndex = list.SelectedIndex;
        }
        else if (list == MotionAsset)
        {
            vm.MotionIndex = list.SelectedIndex;
        }
    }

    // A replaced ItemsSource transiently clears selection. Only user selections should change the draft.
    private static void Choose(object? sender, Action<RigAnimatorViewModel, int> select)
    {
        if (sender is SelectingItemsControl { DataContext: RigAnimatorViewModel vm, SelectedIndex: >= 0 } list)
        {
            select(vm, list.SelectedIndex);
        }
    }

    private void SelectParameterIndex(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.ParameterIndex = index);

    private void SelectChildIndex(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.ChildIndex = index);

    private void SelectChildMotion(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.ChildMotion = index);

    private void SelectAxisX(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.AxisX = index);

    private void SelectAxisY(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.AxisY = index);

    private void SelectDirectAxis(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.DirectAxis = index);

    private void SelectMaskRow(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.MaskRow = index);

    private void SelectSourceEntry(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.SourceEntry = index);

    private void SelectDestinationEntry(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.DestinationEntry = index);

    private void SelectRepeatedIndex(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.RepeatedIndex = index);

    private void SelectInterruption(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.Interruption = index);

    private void SelectConditionIndex(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.ConditionIndex = index);

    private void SelectConditionParameter(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.ConditionParameter = index);

    private void SelectComparisonIndex(object? sender, SelectionChangedEventArgs args) =>
        Choose(sender, static (vm, index) => vm.ComparisonIndex = index);

    private void SelectBlendMode(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { DataContext: RigAnimatorViewModel vm, SelectedIndex: >= 0 } list)
        {
            vm.BlendMode = list.SelectedIndex;
        }
    }

    private void SelectFrom(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { DataContext: RigAnimatorViewModel vm, SelectedIndex: >= 0 } list)
        {
            vm.FromIndex = list.SelectedIndex;
        }
    }

    private void SelectTo(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { DataContext: RigAnimatorViewModel vm, SelectedIndex: >= 0 } list)
        {
            vm.ToIndex = list.SelectedIndex;
        }
    }
}
