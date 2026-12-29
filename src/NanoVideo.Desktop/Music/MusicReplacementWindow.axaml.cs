using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Music;

internal sealed partial class MusicReplacementWindow : Window
{
    public MusicReplacementWindow(MusicReplacementViewModel model)
    {
        InitializeComponent();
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
