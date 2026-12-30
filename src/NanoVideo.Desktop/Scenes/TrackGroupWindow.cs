using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Scenes;

internal sealed class TrackGroupWindow : Window
{
    internal TrackGroupWindow(TrackGroupViewModel model)
    {
        Title = UiLanguage.Get("TrackGroupTitle");
        Width = 880;
        Height = 598;
        MinWidth = 724;
        MinHeight = 488;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        model.CloseRequested += result => Close(result);
        Closed += (_, _) => model.StopReading();
        DataContext = model;
        Content = new TrackGroupView();
        WindowHeader.Attach(this);
    }
}
