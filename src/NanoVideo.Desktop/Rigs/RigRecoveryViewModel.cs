using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigRecoveryViewModel(string name, bool present, Action restore, Action discard)
{
    public string Name { get; } = name;
    public RelayCommand Restore { get; } = new(restore, () => present);
    public RelayCommand Discard { get; } = new(discard);
}
