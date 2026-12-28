using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TextDraft(Guid id, string original) : ObservableObject
{
    public Guid Id { get; } = id;

    [ObservableProperty]
    private string content = original;
}
