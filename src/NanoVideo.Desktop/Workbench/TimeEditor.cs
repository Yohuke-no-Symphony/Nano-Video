using Avalonia;
using Avalonia.Data;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Workbench;

internal sealed class TimeEditor : ScalarEditor
{
    public static readonly StyledProperty<FrameRate?> FrameRateProperty =
        AvaloniaProperty.Register<TimeEditor, FrameRate?>(nameof(FrameRate));
    public static readonly StyledProperty<VideoTime> TimeProperty =
        AvaloniaProperty.Register<TimeEditor, VideoTime>(nameof(Time), defaultBindingMode: BindingMode.TwoWay);

    private readonly VideoTimeDrawer drawer;

    public TimeEditor() : this(new VideoTimeDrawer())
    {
    }

    private TimeEditor(VideoTimeDrawer drawer) : base(drawer)
    {
        this.drawer = drawer;
    }

    public FrameRate? FrameRate { get => GetValue(FrameRateProperty); set => SetValue(FrameRateProperty, value); }
    public VideoTime Time { get => GetValue(TimeProperty); set => SetValue(TimeProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FrameRateProperty)
        {
            drawer.Rate = FrameRate is null ? null : VideoFormats.FormatRate(FrameRate);
        }
        else if (change.Property == TimeProperty)
        {
            SetCurrentValue(ValueProperty, Time.TotalSeconds);
        }
        else if (change.Property == ValueProperty)
        {
            SetCurrentValue(TimeProperty, VideoTime.FromSeconds(Value));
        }
    }
}
