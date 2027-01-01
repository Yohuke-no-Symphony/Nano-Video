using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class PreviewAudioViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSilent))]
    private double volume = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSilent))]
    private bool isMuted;

    public bool IsSilent => IsMuted || Volume == 0;
    public double OutputVolume => IsMuted ? 0 : Volume;

    public event Action<double>? VolumeChanged;
    public event Action<double>? OutputChanged;

    partial void OnVolumeChanged(double value)
    {
        VolumeChanged?.Invoke(value);
        if (!IsMuted)
        {
            OutputChanged?.Invoke(value);
        }
    }

    partial void OnIsMutedChanged(bool value) => OutputChanged?.Invoke(OutputVolume);
}
