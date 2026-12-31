using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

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

    private void OnMovePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        e.Handled = true;
        BeginMoveDrag(e);
    }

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
