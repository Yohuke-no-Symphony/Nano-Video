using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorToggle(bool initial, Action<bool> commit) : ObservableObject
{
    private bool value = initial;

    public bool Checked
    {
        get => value;
        set
        {
            if (SetProperty(ref this.value, value))
            {
                commit(value);
            }
        }
    }
}
