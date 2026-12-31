using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class DriverStackViewModel : ObservableObject
{
    private readonly Lazy<DriverStepViewModel[]> details;
    private DriverStep[]? pending;

    public DriverStackViewModel(PropertyDriver[] drivers, bool expanded, Action<bool> remember,
        Func<PropertyDriver, string> describe, Action<PropertyDriver[]> change, Action<PropertyDriver?> edit)
    {
        details = new(() => drivers.Select((_, i) => new DriverStepViewModel(drivers, i, describe, change, edit)).ToArray());
        Expanded = expanded;
        Expand = new(() =>
        {
            Expanded = !Expanded;
            remember(Expanded);
        });
        Add = new(() => edit(null));
    }

    public DriverStepViewModel[] Steps => RefreshSteps();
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

    partial void OnExpandedChanged(bool value)
    {
        if (value)
        {
            RefreshSteps();
        }
    }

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
        // Keep just the latest frame while folded. Explicit access to Steps must also see that frame.
        pending = result.Steps;
        if (Expanded)
        {
            RefreshSteps();
        }
    }

    private DriverStepViewModel[] RefreshSteps()
    {
        var rows = details.Value;
        if (pending is not { } latest)
        {
            return rows;
        }
        pending = null;
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i].Update(i < latest.Length ? latest[i] : null);
        }
        return rows;
    }
}
