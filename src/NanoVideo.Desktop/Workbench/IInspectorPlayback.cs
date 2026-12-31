using System.ComponentModel;

namespace NanoVideo.Desktop.Workbench;

/// <summary>Controls a local preview. Times are in seconds and each preview owns its playback clock.</summary>
public interface IInspectorPlayback : INotifyPropertyChanged
{
    double Position { get; set; }
    double Duration { get; }
    bool IsPlaying { get; }
    bool CanPlay { get; }
    void TogglePlayback();
    void Pause();
}
