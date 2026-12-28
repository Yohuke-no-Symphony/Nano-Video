using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Scenes;

public sealed class TrackGroupWindow : Window
{
    public TrackGroupWindow(string[] tracks, IReadOnlyList<string> groupNames, int[] defaults, int[] assignments)
    {
        Title = UiLanguage.Get("TrackGroupTitle");
        Width = 590;
        Height = 620;
        MinWidth = 420;
        MinHeight = 310;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush.Parse("#1B1D20");
        TrackGroupViewModel model = new(tracks, groupNames, defaults, assignments);
        model.CloseRequested += result => Close(result);
        DataContext = model;
        Content = new TrackGroupView();
    }
}
