using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Music;

internal sealed class MusicRow(MusicController value, int references, MusicOrigin origin) : ObservableObject
{
    public MusicController Value { get; private set; } = value;
    public string Name => Value.Name;
    public MusicOrigin Origin { get; private set; } = origin;
    public int References => references;
    public string Usage => UiLanguage.Format("MusicUses", References);

    public void Replace(MusicController next, MusicOrigin? source = null)
    {
        var rename = Name != next.Name;
        Value = next;
        if (rename)
        {
            OnPropertyChanged(nameof(Name));
        }
        if (source != null && source != Origin)
        {
            Origin = source;
            OnPropertyChanged(nameof(Origin));
        }
    }
}
