using Avalonia.Controls;

namespace NanoVideo.Desktop.Startup;

internal sealed partial class ProjectSplashWindow : Window
{
    internal ProjectSplashWindow(ProjectSplashViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Closing += (_, args) =>
        {
            if (!args.IsProgrammatic && args.CloseReason == WindowCloseReason.WindowClosing)
            {
                args.Cancel = true;
                model.CancelCommand.Execute(null);
            }
        };
    }

    internal ProjectSplashViewModel Model => (ProjectSplashViewModel)DataContext!;

    internal void Present(Window? owner)
    {
        if (IsVisible)
        {
            return;
        }
        if (owner is { IsVisible: true })
        {
            Show(owner);
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Show();
        }
    }
}
