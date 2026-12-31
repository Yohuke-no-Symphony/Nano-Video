using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Tasks;

internal sealed class TaskRowViewModel : ObservableObject, ITaskProgress
{
    private StudioTaskSnapshot snapshot;

    public TaskRowViewModel(StudioTaskSnapshot snapshot, IStudioTaskService service)
    {
        this.snapshot = snapshot;
        CancelCommand = new RelayCommand(() => service.RequestCancel(Id), () => CanCancel);
    }

    public Guid Id => snapshot.Id;
    public string Name => UiLanguage.Get(snapshot.Name);
    public string? Scope => snapshot.ScopeDisplayName;
    public bool IsFinished => snapshot.IsFinished;
    public bool Failed => snapshot.State == StudioTaskState.Failed;
    public bool CanCancel => snapshot.CanCancel;
    public IRelayCommand CancelCommand { get; }
    public string CancelName => UiLanguage.Format("Tasks.CancelNamed", Name);
    public string Stage => snapshot.State == StudioTaskState.Running && snapshot.Progress.Stage is { Length: > 0 } key
        ? UiLanguage.Get(key) : UiLanguage.Get("Tasks." + snapshot.State);
    public bool IsIndeterminate => !IsFinished && snapshot.Progress.Fraction is null;
    public double Value => snapshot.State == StudioTaskState.Succeeded ? 1 : snapshot.Progress.Fraction ?? 0;
    public string Percentage => IsIndeterminate ? "" : $"{Math.Floor(Math.BitIncrement(Value * 100))}%";
    public string? Detail => snapshot.ErrorSummary ?? snapshot.Progress.Detail;
    public string Description => string.Join(Environment.NewLine, new[] { Name, Scope, Stage, snapshot.ErrorSummary,
        snapshot.Progress.Detail }.Where(text => !string.IsNullOrEmpty(text)));

    public void Update(StudioTaskSnapshot value)
    {
        if (snapshot == value)
        {
            return;
        }
        snapshot = value;
        RefreshLanguage();
        CancelCommand.NotifyCanExecuteChanged();
    }

    public void RefreshLanguage() => OnPropertyChanged(string.Empty);
}
