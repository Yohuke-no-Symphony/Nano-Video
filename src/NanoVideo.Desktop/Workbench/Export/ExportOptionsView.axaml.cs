using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ExportOptionsView : UserControl
{
    public ExportOptionsView()
    {
        InitializeComponent();
    }

    private void ShowRates(object? sender, RoutedEventArgs args) =>
        ShowChoices((Button)sender!, VideoFormats.Rates, value => ((ExportOptionsViewModel)DataContext!).Rate = value);

    private void ShowScales(object? sender, RoutedEventArgs args) =>
        ShowChoices((Button)sender!, ["25%", "50%", "75%", "100%", "150%", "200%"],
            value => ((ExportOptionsViewModel)DataContext!).Scale = value.TrimEnd('%'));

    private static void ShowChoices(Button anchor, IEnumerable<string> entries, Action<string> apply)
    {
        var menu = new MenuFlyout();
        foreach (var entry in entries)
        {
            var item = new MenuItem { Header = entry };
            item.Click += (_, _) => apply(entry);
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor);
    }
}
