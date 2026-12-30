using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Music;

internal sealed partial class MusicReplacementWindow : Window
{
    public MusicReplacementWindow(MusicReplacementViewModel model)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model;
        Closed += (_, _) => model.Dispose();
    }

    private void Confirm(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MusicReplacementViewModel { CanSave: true })
        {
            Close(true);
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);

    private void OnlyMusic(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MusicReplacementViewModel { CanReplaceOnly: true } model)
        {
            model.UseSongOnly();
            Close(true);
        }
    }
}
