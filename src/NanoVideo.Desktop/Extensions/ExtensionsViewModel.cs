using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Extensions;

internal sealed class ExtensionsViewModel : ObservableObject
{
    private readonly DesktopExtensions extensions;
    private string? selected;
    private string description = "";

    public ExtensionsViewModel(DesktopExtensions extensions, Func<Task<string?>> pick, Func<string, Task<bool>> confirm)
    {
        this.extensions = extensions;
        Install = new AsyncRelayCommand(() => Run(async () =>
        {
            if (await pick() is { } path)
            {
                var package = DesktopExtensionPackage.Read(path);
                extensions.Install(package);
                OnPropertyChanged(nameof(Installed));
                Selected = package.Manifest.Id;
                Describe();
            }
        }));
        Enable = new AsyncRelayCommand(() => Run(async () =>
        {
            var package = extensions.Read(Selected!);
            if (await confirm(Details(package)))
            {
                extensions.Authorize(package.Manifest.Id, package.Digest);
                Describe();
            }
        }), () => Selected is not null && (!extensions.Enabled(Selected) || !extensions.Authorized(Selected)));
        Disable = new RelayCommand(() => _ = Run(() =>
        {
            extensions.Disable(Selected!);
            Describe();
            Description += "\n" + UiLanguage.Get("DesktopExtensionRestart");
            return Task.CompletedTask;
        }), () => Selected is not null && (extensions.Authorized(Selected) || extensions.Enabled(Selected)));
        Selected = Installed.FirstOrDefault();
        if (Selected is null)
        {
            Description = string.Join("\n", extensions.Errors.Values);
        }
    }

    public string[] Installed => extensions.Installed.ToArray();
    public string? Selected
    {
        get => selected;
        set
        {
            if (SetProperty(ref selected, value))
            {
                Describe();
            }
        }
    }

    public string Description
    {
        get => description;
        private set => SetProperty(ref description, value);
    }

    public ICommand Install { get; }
    public IRelayCommand Enable { get; }
    public IRelayCommand Disable { get; }

    private void Describe()
    {
        try
        {
            if (Selected is not { } id)
            {
                Description = "";
                return;
            }
            var package = extensions.Inspect(id);
            var running = extensions.Running(id);
            Description = Details(package) +
                (extensions.Errors.TryGetValue(id, out var error) ? "\n" + error : "") +
                (running is not null && running.Digest != package.Digest
                    ? "\n" + UiLanguage.Format("DesktopExtensionRunning", running.Manifest.Version, running.Digest) : "");
        }
        catch (Exception error)
        {
            Description = error.Message;
        }
        finally
        {
            Enable.NotifyCanExecuteChanged();
            Disable.NotifyCanExecuteChanged();
        }
    }

    private static string Details(DesktopExtensionPackage package) =>
        $"{package.Manifest.Id}   {package.Manifest.Version} · Avalonia {package.Manifest.AvaloniaVersion}\nSHA-256 {package.Digest}";

    private async Task Run(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception error)
        {
            Description = error.GetBaseException().Message;
        }
    }
}
