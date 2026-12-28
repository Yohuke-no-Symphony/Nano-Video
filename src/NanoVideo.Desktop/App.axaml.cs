using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ViewModels;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop;

public sealed partial class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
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
            desktop.MainWindow = desktop.Args switch
            {
                ["--verify-preview"] => Rendering.PreviewProbe.Create(),
                ["--measure-preview", var path] => Rendering.PreviewBenchmark.Create(desktop, path, Program.EntryTime),
                _ => CreateStudioWindow(desktop.Args)
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static MainWindow CreateStudioWindow(string[]? args)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NanoVideo");
        var host = new Studio.StudioHost(directory);
        UiLanguage.Use(host.Settings.Language, true);
        return host.Create(args?.FirstOrDefault(a => a.EndsWith(".nvproj", StringComparison.OrdinalIgnoreCase) ||
            a.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase)),
            args is null or []);
    }

    internal static MainWindow CreateMainWindow()
    {
        return new()
        {
            DataContext = new MainWindowViewModel(ProjectDocument.CreateDefault(UiLanguage.Get("UntitledProject")))
        };
    }
}
