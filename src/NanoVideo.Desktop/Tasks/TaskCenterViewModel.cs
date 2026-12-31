using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Tasks;

internal sealed class TaskCenterViewModel : ObservableObject, IDisposable
{
    private readonly IStudioTaskService service;
    private readonly Guid? scope;
    private int pending;
    private bool disposed;

    public TaskCenterViewModel(IStudioTaskService service, Guid? scope = null)
    {
        this.service = service;
        this.scope = scope;
        BackgroundCommand = new RelayCommand(() =>
        {
            background = RefreshTask?.Id;
            Refresh();
        });
        ClearHistoryCommand = new RelayCommand(service.ClearHistory, () => HasHistory);
        service.Changed += OnChanged;
        UiLanguage.Changed += RefreshLanguage;
        Refresh();
    }

    public ObservableCollection<TaskRowViewModel> CurrentTasks { get; } = [];
    public ObservableCollection<TaskRowViewModel> RecentTasks { get; } = [];
    public int ActiveCount => CurrentTasks.Count;
    public string Title => UiLanguage.Get("Tasks.Title");
    public string ClearName => UiLanguage.Get("Tasks.Clear");
    public string CurrentTitle => UiLanguage.Get("Tasks.Current");
    public string HistoryTitle => UiLanguage.Get("Tasks.History");
    public string EmptyText => UiLanguage.Get("Tasks.Empty");
    public string ButtonName => UiLanguage.Format("Tasks.Button", ActiveCount);
    public bool HasCurrentTasks => ActiveCount > 0;
    public bool HasHistory => RecentTasks.Count > 0;
    public bool IsEmpty => !HasCurrentTasks && !HasHistory;
    private Guid? background;
    public IRelayCommand BackgroundCommand { get; }
    public TaskRowViewModel? RefreshTask { get; private set; }
    public bool CanBackground { get; private set; }
    public bool IsCompiling { get; private set; }
    public IRelayCommand ClearHistoryCommand { get; }
    public bool IsEditingRestricted { get; private set; }
    public event Action<bool>? EditingRestrictionChanged;

    public void Dispose()
    {
        disposed = true;
        service.Changed -= OnChanged;
        UiLanguage.Changed -= RefreshLanguage;
    }

    private void RefreshLanguage()
    {
        OnPropertyChanged(string.Empty);
        foreach (var row in CurrentTasks.Concat(RecentTasks))
        {
            row.RefreshLanguage();
        }
    }

    private void OnChanged(object? sender, EventArgs args)
    {
        // A submission on the UI thread also supplies the row for the preview overlay.
        if (Dispatcher.UIThread.CheckAccess())
        {
            Refresh();
        }
        else if (Interlocked.Exchange(ref pending, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref pending, 0);
                Refresh();
            }, DispatcherPriority.Background);
        }
    }

    private void Refresh()
    {
        if (disposed)
        {
            return;
        }
        var count = ActiveCount;
        var history = HasHistory;
        var snapshots = service.GetSnapshots();
        var restricted = scope is { } id && service.IsEditingRestricted(id);
        if (IsEditingRestricted != restricted)
        {
            IsEditingRestricted = restricted;
            EditingRestrictionChanged?.Invoke(IsEditingRestricted);
        }
        Synchronize(CurrentTasks, snapshots.Where(item => !item.IsFinished));
        Synchronize(RecentTasks, snapshots.Where(item => item.IsFinished));
        var local = snapshots.Where(item => !item.IsFinished && item.ScopeId == scope && scope.HasValue).ToArray();
        var compiling = local.Any(item => item.Name == "Tasks.CompileScripts" || item.Progress.Stage == "Tasks.CompileScripts");
        var refresh = local.FirstOrDefault(item => item.Name is "Tasks.RefreshAssets" or "Tasks.ImportMedia") ??
            local.FirstOrDefault(item => item.Name == "Tasks.PrepareAssets" && item.Id != background);
        var next = CurrentTasks.FirstOrDefault(row => row.Id == refresh?.Id);
        if (RefreshTask != next || IsCompiling != compiling)
        {
            RefreshTask = next;
            IsCompiling = compiling;
            CanBackground = refresh?.Name == "Tasks.PrepareAssets";
            OnPropertyChanged(nameof(RefreshTask));
            OnPropertyChanged(nameof(IsCompiling));
            OnPropertyChanged(nameof(CanBackground));
        }
        if (count == ActiveCount && history == HasHistory)
        {
            return;
        }
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(ButtonName));
        OnPropertyChanged(nameof(HasCurrentTasks));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(IsEmpty));
        ClearHistoryCommand.NotifyCanExecuteChanged();
    }

    private void Synchronize(ObservableCollection<TaskRowViewModel> rows, IEnumerable<StudioTaskSnapshot> snapshots)
    {
        var index = 0;
        foreach (var snapshot in snapshots)
        {
            if (index >= rows.Count || rows[index].Id != snapshot.Id)
            {
                var existing = rows.FirstOrDefault(row => row.Id == snapshot.Id);
                if (existing is null)
                {
                    rows.Insert(index, new(snapshot, service));
                }
                else
                {
                    rows.Move(rows.IndexOf(existing), index);
                }
            }
            rows[index++].Update(snapshot);
        }
        while (rows.Count > index)
        {
            rows.RemoveAt(rows.Count - 1);
        }
    }
}
