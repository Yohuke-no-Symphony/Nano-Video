using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ShortcutRow(WorkbenchAction command, KeyGesture? binding) : ObservableObject
{
    public WorkbenchAction Command { get; } = command;
    public string Title => Command.Label;
    public string Group => UiLanguage.Get(Command.Group);
    public string Display => ShortcutMap.Display(Gesture);
    public IReadOnlyList<string> Keycaps => ShortcutMap.Keycaps(Gesture);

    public bool Matches(string query) => query.Length == 0 ||
        Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Group.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Display.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Keycaps.Any(key => key.Contains(query, StringComparison.OrdinalIgnoreCase));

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
