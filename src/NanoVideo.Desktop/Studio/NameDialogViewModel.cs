using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class NameDialogViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAccept))]
    private string? text;

    [ObservableProperty]
    private bool optionEnabled;

    public bool RequireText { get; init; }
    public bool CanAccept => !RequireText || !string.IsNullOrWhiteSpace(Text);
}
