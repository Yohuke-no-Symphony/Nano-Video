using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.ViewModels;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop;

public sealed partial class App : Avalonia.Application
{
    internal WorkbenchTheme Theme { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Theme = new(this);
        UiLanguage.InstallResources();
        DataTemplates.Add(new FuncDataTemplate<UiLabel>((label, _) =>
        {
            var text = new TextBlock();
            label.Bind(text, TextBlock.TextProperty);
            return text;
        }));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            switch (desktop.Args)
            {
                case ["--verify-preview"]:
                    desktop.MainWindow = Rendering.PreviewProbe.Create();
                    break;
                case ["--measure-preview", var path, ..]:
                    desktop.MainWindow = Rendering.PreviewBenchmark.Create(desktop, path, Program.EntryTime,
                        desktop.Args is [_, _, "--simplified"]);
                    break;
                default:
                    StartDesktop(desktop);
                    break;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void StartDesktop(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var host = new Studio.StudioHost(UserDataDirectory.Current);
        UiLanguage.Use(host.Settings.Language, true);
        var startup = new DesktopStartupCoordinator(host, desktop);
        var path = desktop.Args?.FirstOrDefault(a => a.EndsWith(".nvproj", StringComparison.OrdinalIgnoreCase) ||
            a.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase));
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = startup.StartAsync(path));
    }

    internal static MainWindow CreateMainWindow()
    {
        return new()
        {
            DataContext = new MainWindowViewModel(ProjectDocument.CreateDefault(UiLanguage.Get("UntitledProject")))
        };
    }
}
