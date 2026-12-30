using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineSettingsView : UserControl
{
    public TimelineSettingsView()
    {
        InitializeComponent();
        var sizes = new MenuFlyout();
        foreach (var (width, height) in TimelineSettingsViewModel.Sizes)
        {
            sizes.Items.Add(new MenuItem
            {
                Header = $"{width} × {height}", Command = new RelayCommand(() => Model.SetSize(width, height))
            });
        }
        SizePresets.Flyout = sizes;
        var rates = new MenuFlyout();
        foreach (var rate in VideoFormats.Rates)
        {
            rates.Items.Add(new MenuItem { Header = $"{rate} fps", Command = new RelayCommand(() => Model.Rate = rate) });
        }
        RatePresets.Flyout = rates;
    }

    private TimelineSettingsViewModel Model => (TimelineSettingsViewModel)DataContext!;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Source is TextBox && e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            (e.Key == Key.Enter ? Model.ApplyCommand : Model.RevertCommand).Execute(null);
        }
    }
}
