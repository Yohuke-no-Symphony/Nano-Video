using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoVideo.Desktop.ViewModels;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Views;

internal sealed partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = new AboutViewModel();
    }

    public static void Open(Window owner)
    {
        if (owner.OwnedWindows.OfType<AboutWindow>().FirstOrDefault() is { } existing)
        {
            existing.Activate();
            return;
        }
        new AboutWindow().Show(owner);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
