using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ShortcutRow(WorkbenchCommand command, KeyGesture? binding) : ObservableObject
{
    public WorkbenchCommand Command { get; } = command;
    public string Title => Command.Label;
    public string Group => UiLanguage.Get(Command.Group);
    public string Display => ShortcutMap.Display(Gesture);
    public IReadOnlyList<string> Keycaps => ShortcutMap.Keycaps(Gesture);

    public void RefreshLabels()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Group));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    [NotifyPropertyChangedFor(nameof(Keycaps))]
    private KeyGesture? gesture = binding;
}
