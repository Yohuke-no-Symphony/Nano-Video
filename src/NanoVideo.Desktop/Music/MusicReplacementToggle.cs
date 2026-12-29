using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Music;

internal sealed class MusicReplacementToggle(MusicReplacementInput input, bool follow, Action changed) : ObservableObject
{
    private bool enabled = follow;

    public MusicReplacementInput Input => input;
    public string Label => input.Label;

    public bool Follow
    {
        get => enabled;
        set
        {
            if (SetProperty(ref enabled, value))
            {
                changed();
            }
        }
    }
}
