using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorWindow : UserControl
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / 30) };
    private readonly Stopwatch elapsed = new();

    public RigAnimatorWindow()
    {
        InitializeComponent();
        SizeChanged += (_, args) =>
        {
            var narrow = args.NewSize.Width < 600;
            if (narrow == (Split.ColumnDefinitions.Count == 1))
            {
                return;
            }
            Split.ColumnDefinitions = ColumnDefinitions.Parse(narrow ? "*" : "*,4,1.05*");
            Split.RowDefinitions = RowDefinitions.Parse(narrow ? "*,4,1.25*" : "*");
            Grid.SetColumn(Divider, narrow ? 0 : 1);
            Grid.SetColumn(Details, narrow ? 0 : 2);
            Grid.SetRow(Divider, narrow ? 1 : 0);
            Grid.SetRow(Details, narrow ? 2 : 0);
            Divider.ResizeDirection = narrow ? GridResizeDirection.Rows : GridResizeDirection.Columns;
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
    }

    private void SelectItem(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not SelectingItemsControl { DataContext: RigAnimatorViewModel vm, SelectedIndex: >= 0 } list)
        {
            return;
        }
        if (list == MotionLayers)
        {
            vm.LayerIndex = list.SelectedIndex;
        }
        else if (list == MotionStates)
        {
            vm.StateIndex = list.SelectedIndex;
        }
        else if (list == MotionTransitions)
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
