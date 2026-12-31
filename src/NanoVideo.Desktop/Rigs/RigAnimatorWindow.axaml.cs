using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorWindow : UserControl
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / 30) };
    private readonly Stopwatch elapsed = new();

    public RigAnimatorWindow()
    {
        InitializeComponent();
        RigEditorLayout.Connect(Split, Sidebar, GraphArea, Details, LeftGrip, Divider);
        Split.DataContextChanged += (_, _) => RestoreColumns();
        Split.SizeChanged += (_, _) => RestoreColumns();
        LeftGrip.DragCompleted += (_, _) => RememberColumns();
        Divider.DragCompleted += (_, _) => RememberColumns();
        EditorListDrop.Attach(MotionStates,
            (row, index) => Model?.CanDropMotion(row.Id, index) == true,
            (row, index) => Model?.DropMotion(row.Id, index));
        EditorListDrop.Attach(BlendChildren,
            (row, index) => Model?.CanDropChild(row.Id, index) == true,
            (row, index) => Model?.DropChild(row.Id, index));
        EditorListDrop.Attach(MotionLayers.Rows,
            (row, index) => Model?.CanDropMask(row.Id, index) == true,
            (row, index) => Model?.DropMask(row.Id, index));
        MotionLayers.Reordered += (from, to) => Model?.ReorderLayer(from, to);
        Priorities.Reordered += (from, to) => Model?.ReorderEdge(from, to);
        GroupButton.Click += (_, _) => StateGraph.Group();
        FitButton.Click += (_, _) => StateGraph.Fit();
        foreach (var field in Split.GetLogicalDescendants().OfType<ScalarEditor>())
        {
            field.DragStarted += () => Model?.BeginGesture();
            field.DragFinished += commit => Model?.EndGesture(commit);
        }
        MaskSlider.AddHandler(PointerPressedEvent, (_, _) => Model?.BeginGesture(), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        MaskSlider.AddHandler(PointerReleasedEvent, (_, _) => Model?.EndGesture(true), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        MotionTransitions.Tapped += (_, _) => Model?.SelectEdge(MotionTransitions.SelectedIndex);
        Priorities.Tapped += (_, _) => Model?.SelectEdge(Priorities.SelectedIndex);
        MotionStates.Tapped += (_, _) => Model?.SelectNode(MotionStates.SelectedIndex);
        MaskSlider.AddHandler(PointerCaptureLostEvent, (_, _) => Model?.EndGesture(false), Avalonia.Interactivity.RoutingStrategies.Tunnel);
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
    }

    private RigAnimatorViewModel? Model => DataContext as RigAnimatorViewModel;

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
        else if (list == BlendModes)
        {
            vm.BlendMode = list.SelectedIndex;
        }
        else if (list == ParameterKinds)
        {
            vm.ParameterKind = list.SelectedIndex;
        }
        else if (list == MotionStates)
        {
            vm.StateIndex = list.SelectedIndex;
        }
        else if (list == MotionTransitions || list == Priorities)
        {
            vm.TransitionIndex = list.SelectedIndex;
        }
        else if (list == EntryState)
        {
            vm.InitialStateIndex = list.SelectedIndex;
        }
        else if (list == MotionAsset)
        {
            vm.MotionIndex = list.SelectedIndex;
        }
        else if (list == MotionFrom)
        {
            vm.FromIndex = list.SelectedIndex;
        }
        else if (list == MotionTo)
        {
            vm.ToIndex = list.SelectedIndex;
        }
    }
}
