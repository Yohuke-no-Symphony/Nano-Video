using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class DriverStackViewModel : ObservableObject
{
    public DriverStackViewModel(PropertyDriver[] drivers, bool expanded, Action<bool> remember,
        Func<PropertyDriver, string> describe, Action<PropertyDriver[]> change, Action<PropertyDriver?> edit)
    {
        Expanded = expanded;
        Expand = new(() =>
        {
            Expanded = !Expanded;
            remember(Expanded);
        });
        Add = new(() => edit(null));
        Steps = drivers.Select((_, i) => new DriverStepViewModel(drivers, i, describe, change, edit)).ToArray();
    }

    public DriverStepViewModel[] Steps { get; }
    public RelayCommand Add { get; }
    public RelayCommand Expand { get; }
    public bool IsBaked { get; init; }
    public bool CanBake { get; init; }
    public RelayCommand? Bake { get; init; }
    public RelayCommand? EditBake { get; init; }
    public RelayCommand? Restore { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    private bool expanded;

    public string Icon => Expanded ? "ChevronDown" : "ChevronRight";

    [ObservableProperty]
    private string result = "";

    [ObservableProperty]
    private string manual = "";

    [ObservableProperty]
    private string? error;

    public void Update(PropertyResult result, string? error)
    {
        Manual = result.Base.ToString();
        Result = result.Value.ToString();
        Error = error;
        for (var i = 0; i < Steps.Length; i++)
        {
            Steps[i].Update(i < result.Steps.Length ? result.Steps[i] : null);
        }
    }
}
