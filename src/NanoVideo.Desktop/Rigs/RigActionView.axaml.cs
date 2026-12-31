using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigActionView : UserControl
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / 60) };
    private readonly Stopwatch elapsed = new();

    public RigActionView()
    {
        InitializeComponent();
        foreach (var editor in KeyFields.GetLogicalDescendants().OfType<ScalarEditor>())
        {
            editor.DragStarted += () => Model?.BeginPoseEdit();
            editor.DragFinished += commit => Model?.FinishPoseEdit(!commit);
        }
        DurationEditor.DragStarted += () => Model?.BeginDuration();
        DurationEditor.DragFinished += commit => Model?.FinishDuration(commit);
        RigEditorLayout.Connect(Split, Channels, Preview, Details, ChannelDivider, DetailDivider);
        Split.SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < 880;
            if (compact != MoreTools.IsVisible)
            {
                MoreTools.Flyout!.Hide();
                MoreTools.IsVisible = compact;
                foreach (var tools in new[] { ModeTools, KeyTools, ZoomTools })
                {
                    if (compact)
                    {
                        Toolbar.Children.Remove(tools);
                        OverflowTools.Children.Add(tools);
                    }
                    else
                    {
                        OverflowTools.Children.Remove(tools);
                        Toolbar.Children.Insert(Toolbar.Children.Count - 1, tools);
                    }
                }
            }
            var column = Split.ColumnDefinitions[0];
            column.MaxWidth = e.NewSize.Width * (Split.ColumnDefinitions.Count == 3 ? .5 : .4);
            column.MinWidth = Math.Min(column.MaxWidth, 104);
        };
        RigEditorLayout.FitRows(ChannelPort, MotionChannels);
        ZoomIn.Click += (_, _) => Sheet.Zoom(1.5);
        ZoomOut.Click += (_, _) => Sheet.Zoom(1 / 1.5);
        Fit.Click += (_, _) => Sheet.Fit();
        MotionRecord.IsCheckedChanged += (_, _) => Stop();
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (timer.IsEnabled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
                e.Source is Avalonia.Visual source && source != Play && !Play.IsVisualAncestorOf(source) &&
                !MotionPreview.IsVisualAncestorOf(source) && source != MotionPreview)
            {
                Stop();
            }
        }, RoutingStrategies.Tunnel, true);
        Play.Click += (_, _) => TogglePlayback();
        timer.Tick += (_, _) =>
        {
            if (Model is not { IsDisposed: false, HasDuration: true } vm || !IsEffectivelyVisible || vm.Recording)
            {
                Stop();
                return;
            }
            var next = vm.PreviewTime + elapsed.Elapsed.TotalSeconds * vm.PlaybackRate;
            elapsed.Restart();
            vm.PreviewTime = vm.LoopPlayback ? next % vm.Duration : next;
            if (vm.PreviewTime >= vm.Duration)
            {
                Stop();
            }
        };
        DetachedFromVisualTree += (_, _) => Stop();
        DataContextChanged += (_, _) => Stop();
    }

    private RigAnimatorViewModel? Model => DataContext as RigAnimatorViewModel;

    internal void TogglePlayback()
    {
        if (timer.IsEnabled)
        {
            Stop();
        }
        else if (Model is { IsDisposed: false, HasDuration: true, Frame: not null } vm && IsEffectivelyVisible)
        {
            if (vm.PreviewTime >= vm.Duration)
            {
                vm.PreviewTime = 0;
            }
            vm.Recording = false;
            PlayIcon.Kind = "Pause";
            elapsed.Restart();
            timer.Start();
        }
    }

    private void Stop()
    {
        timer.Stop();
        PlayIcon.Kind = "Play";
    }
}
