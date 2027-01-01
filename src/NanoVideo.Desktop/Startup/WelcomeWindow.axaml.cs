using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

public sealed partial class WelcomeWindow : Window
{
    private WelcomeViewModel Model => (WelcomeViewModel)DataContext!;
    private readonly CancellationTokenSource lifetime = new();

    public WelcomeWindow()
    {
        InitializeComponent();
        Header.Connect(this);
        AddHandler(KeyDownEvent, OnProjectKey, RoutingStrategies.Tunnel);
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private async void OnNew(object? sender, RoutedEventArgs e) => await StartAsync(create: true);
    private async void OnOpen(object? sender, RoutedEventArgs e) => await StartAsync();
    private async void OnSettings(object? sender, RoutedEventArgs e) => await new PreferencesWindow(Model.Host).ShowDialog(this);
    private void OnAbout(object? sender, RoutedEventArgs e) => AboutWindow.Open(this);
    private void OnBack(object? sender, RoutedEventArgs e) => Close();
    private void OnClear(object? sender, RoutedEventArgs e) => Model.Search = null;
    private void OnPin(object? sender, RoutedEventArgs e) => Model.Update(Entry(sender), false);

    private void OnProjectKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && Model.CanOpen &&
            e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is null)
        {
            e.Handled = true;
            Open(Model.Selected);
        }
    }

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
        _ = StartAsync(row.Path);
    }

    internal async Task StartAsync(string? path = null, bool create = false)
    {
        if (Model.Busy || !IsVisible)
        {
            return;
        }
        Model.Busy = true;
        Model.Error = "";
        Model.ErrorDetail = null;
        var token = lifetime.Token;
        try
        {
            if (create)
            {
                var draft = new NewProjectViewModel(Model.Host, ProjectDocument.CreateDefault(UiLanguage.Get("UntitledProject")),
                    null, false);
                path = (await new NewProjectDialog(draft).ShowDialog<ProjectFile?>(this))?.Path;
            }
            else if (path is null)
            {
                path = (await StudioUi.Pick(this, UiLanguage.Get("OpenProject"), false, "*.nvproj", "*.nvtimeline")).FirstOrDefault();
            }
            if (path is null || token.IsCancellationRequested)
            {
                return;
            }
            var result = await Model.Host.OpenAsync(Model.Current, path, false, new(this, Token: token));
            if (result.Success && IsVisible)
            {
                Close(result.Studio!.File!.Path);
            }
            else if (result.Error is not null)
            {
                Model.Error = create ? UiLanguage.Format("CreatedProjectFailed", path, result.Error) : result.Error;
                Model.ErrorDetail = result.Detail ?? Model.Error;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Model.Error = ex.Message;
        }
        finally
        {
            Model.Busy = false;
        }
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
