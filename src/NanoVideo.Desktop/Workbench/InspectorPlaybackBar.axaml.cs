using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Workbench;

public sealed partial class InspectorPlaybackBar : UserControl
{
    public InspectorPlaybackBar()
    {
        InitializeComponent();
        Play.Click += (_, _) => Playback?.TogglePlayback();
        Seek.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(Seek).Properties.IsLeftButtonPressed)
            {
                Playback?.Pause();
            }
        }, RoutingStrategies.Tunnel);
        IsEffectivelyVisibleChanged += (_, _) =>
        {
            if (!IsEffectivelyVisible)
            {
                Playback?.Pause();
            }
        };
        DetachedFromVisualTree += (_, _) => Playback?.Pause();
    }

    private IInspectorPlayback? Playback => DataContext as IInspectorPlayback;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty && change.OldValue is IInspectorPlayback previous)
        {
            previous.Pause();
        }
    }
}
