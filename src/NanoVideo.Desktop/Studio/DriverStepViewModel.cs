using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class DriverStepViewModel : ObservableObject
{
    public DriverStepViewModel(PropertyDriver[] drivers, int index, Func<PropertyDriver, string> describe,
        Action<PropertyDriver[]> change, Action<PropertyDriver?> edit)
    {
        var driver = drivers[index];
        Caption = UiLanguage.Get("Driver" + driver.Operation);
        Source = describe(driver);
        Icon = driver.Enabled ? "Eye" : "EyeOff";
        Enabled = driver.Enabled;
        ConstantInput = driver.ControllerId is null && driver.Source is null && driver.Mapping is null;
        Edit = new(() => edit(driver));
        Toggle = new(() => change(drivers.Select(d => d.Id == driver.Id ? d with { Enabled = !d.Enabled } : d).ToArray()));
        Earlier = new(() => Move(index - 1), () => index > 0);
        Later = new(() => Move(index + 1), () => index < drivers.Length - 1);
        Remove = new(() => change(drivers.Where(d => d.Id != driver.Id).ToArray()));

        void Move(int nextIndex)
        {
            var next = drivers.ToArray();
            (next[index], next[nextIndex]) = (next[nextIndex], next[index]);
            change(next);
        }
    }

    public string Caption { get; }
    public string Source { get; }
    public string Icon { get; }
    public bool Enabled { get; }
    private bool ConstantInput { get; }
    public RelayCommand Toggle { get; }
    public RelayCommand Edit { get; }
    public RelayCommand Earlier { get; }
    public RelayCommand Later { get; }
    public RelayCommand Remove { get; }

    [ObservableProperty]
    private string result = "";

    public void Update(DriverStep? step)
    {
        Result = step switch
        {
            { Applied: true, Input: { } input } active when !ConstantInput => $"{input} → {active.Value}",
            { Applied: true } active => $"→ {active.Value}",
            { Applied: false } => UiLanguage.Get("DriverBypassed"),
            _ => "—"
        };
    }
}
