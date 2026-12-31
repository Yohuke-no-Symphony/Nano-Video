using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Scenes;

internal sealed partial class TrackGroupWindow : Window
{
    internal TrackGroupWindow(TrackGroupViewModel model)
    {
        InitializeComponent();
        model.CloseRequested += result => Close(result);
        Closed += (_, _) => model.StopReading();
        DataContext = model;
        WindowHeader.Attach(this);
    }
}
