using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

public sealed partial class WelcomeWindow : Window
{
    private WelcomeViewModel Model => (WelcomeViewModel)DataContext!;

    public WelcomeWindow()
    {
        InitializeComponent();
    }

    private void OnNew(object? sender, RoutedEventArgs e) => Close("new");
    private void OnOpen(object? sender, RoutedEventArgs e) => Close("open");
    private void OnSettings(object? sender, RoutedEventArgs e) => Close("settings");
    private void OnAbout(object? sender, RoutedEventArgs e) => AboutWindow.Open(this);
    private void OnBack(object? sender, RoutedEventArgs e) => Close();
    private void OnClear(object? sender, RoutedEventArgs e) => Model.Search = null;
    private void OnSelected(object? sender, RoutedEventArgs e) => Open(Model.Selected);
    private void OnPin(object? sender, RoutedEventArgs e) => Model.Update(Entry(sender), false);
    private void OnRemove(object? sender, RoutedEventArgs e) => Model.Update(Entry(sender), true);
    private void OnReveal(object? sender, RoutedEventArgs e) => Model.Reveal(Entry(sender));

    private static RecentProjectRow Entry(object? sender) => (RecentProjectRow)((Button)sender!).DataContext!;

    private void Open(RecentProjectRow? row)
    {
        if (row is null)
        {
            return;
        }
        if (!File.Exists(row.Path))
        {
            Model.Error = UiLanguage.Get("RecentProjectMissing");
            return;
        }
        Close(row.Path);
    }

    private void OnDoubleTap(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is null &&
            source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is RecentProjectRow row)
        {
            Open(row);
            e.Handled = true;
        }
    }

    private void OnMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not RecentProjectRow row)
        {
            return;
        }
        Model.Selected = row;
        var menu = new ContextMenu();
        menu.Items.Add(WorkbenchMenu.Item(row.Pinned ? "Unpin" : "Pin", row.PinLabel, () => Model.Update(row, false)));
        menu.Items.Add(WorkbenchMenu.Item("Reveal", UiLanguage.Get("RevealProject"), () => Model.Reveal(row)));
        menu.Items.Add(new Separator());
        menu.Items.Add(WorkbenchMenu.Item("Remove", UiLanguage.Get("RemoveRecentEntry"), () => Model.Update(row, true)));
        menu.Open(Recent);
        e.Handled = true;
    }
}
