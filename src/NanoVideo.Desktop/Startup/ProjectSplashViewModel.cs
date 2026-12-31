using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.ViewModels;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

internal sealed class ProjectSplashViewModel : ObservableObject, ITaskProgress, IDisposable
{
    private readonly IStudioTaskService tasks;
    private StudioTaskHandle? handle;
    private StudioTaskSnapshot? active;
    private StudioTaskProgress progress = new("Tasks.OpenProject");
    private int pending;
    private bool disposed;

    internal ProjectSplashViewModel(IStudioTaskService tasks, string path)
    {
        this.tasks = tasks;
        ProjectName = Path.GetFileNameWithoutExtension(path);
        CancelCommand = new RelayCommand(() => handle?.RequestCancel());
        tasks.Changed += OnChanged;
        UiLanguage.Changed += Notify;
    }

    public AboutViewModel Product { get; } = new();
    public string Version => Product.Version.Split('+')[0];
    public string ProjectName { get; private set; }
    public string Stage => UiLanguage.Get(progress.Stage!);
    public string? Detail => progress.Detail;
    public bool IsIndeterminate => progress.Fraction is null;
    public double Value => progress.Fraction ?? 0;
    public string Percentage => IsIndeterminate ? "" : $"{progress.Completed} / {progress.Total}    {Math.Floor(Math.BitIncrement(Value * 100))}%";
    public bool CanCancel => active?.CanCancel == true;
    public IRelayCommand CancelCommand { get; }

    internal void Track(StudioTaskHandle task)
    {
        handle = task;
        Refresh();
    }

    internal void SetStage(string key, string projectName)
    {
        handle = null;
        active = null;
        ProjectName = projectName;
        progress = new(key);
        Notify();
    }

    private void OnChanged(object? sender, EventArgs args)
    {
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
        if (disposed || handle is null)
        {
            return;
        }
        var next = handle.Snapshot;
        if (next.IsFinished)
        {
            handle = null;
            active = null;
            Notify();
            return;
        }
        if (next == active)
        {
            return;
        }
        active = next;
        progress = next.State == StudioTaskState.Running
            ? next.Progress with { Stage = next.Progress.Stage ?? next.Name }
            : new("Tasks." + next.State);
        Notify();
    }

    private void Notify() => OnPropertyChanged(string.Empty);

    public void Dispose()
    {
        disposed = true;
        tasks.Changed -= OnChanged;
        UiLanguage.Changed -= Notify;
    }
}
