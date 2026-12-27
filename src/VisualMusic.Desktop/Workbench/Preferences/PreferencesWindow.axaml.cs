using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VisualMusic.Desktop.Studio;

namespace VisualMusic.Desktop.Workbench;

internal sealed partial class PreferencesWindow : Window
{
    private readonly StudioHost host;
    private readonly PreferencesViewModel model;
    private Key? captured;

    public PreferencesWindow(StudioHost host, IReadOnlyList<WorkbenchCommand> commands)
    {
        this.host = host;
        InitializeComponent();
        DataContext = model = new(host.Settings, commands);
        Opened += (_, _) => UiLanguage.Changed += model.RefreshLabels;
        Closed += (_, _) => UiLanguage.Changed -= model.RefreshLabels;
        AddHandler(KeyDownEvent, Capture, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, Release, RoutingStrategies.Tunnel);
        Deactivated += (_, _) =>
        {
            captured = null;
            model.Recording = false;
        };
        Pages.SelectionChanged += (_, e) =>
        {
            if (e.Source == Pages)
            {
                model.Recording = false;
            }
        };
    }

    private void Capture(object? sender, KeyEventArgs e)
    {
        if (captured == e.Key)
        {
            e.Handled = true;
            return;
        }
        if (!model.Recording)
        {
            return;
        }
        e.Handled = true;
        if (ShortcutMap.IsModifier(e.Key))
        {
            return;
        }
        captured = e.Key;
        if (e.Key == Key.Escape)
        {
            model.Recording = false;
            return;
        }
        model.Record(new(e.Key, e.KeyModifiers));
    }

    private void Release(object? sender, KeyEventArgs e)
    {
        if (captured == e.Key)
        {
            captured = null;
            e.Handled = true;
        }
    }

    private async void BrowseFolder(object? sender, RoutedEventArgs e) =>
        model.Workspace = await StudioUi.PickFolder(this) ?? model.Workspace;

    private async void BrowseEditor(object? sender, RoutedEventArgs e)
    {
        var paths = await StudioUi.Pick(this, UiLanguage.Get("Ide"), false,
            OperatingSystem.IsWindows() ? "*.exe" : "*");
        if (paths.Length > 0)
        {
            model.EditorPath = paths[0];
        }
    }

    private void Record(object? sender, RoutedEventArgs e)
    {
        model.Error = "";
        model.Recording = !model.Recording;
    }

    private void Clear(object? sender, RoutedEventArgs e) => model.Record(null);
    private void Reset(object? sender, RoutedEventArgs e) => model.Restore();
    private void Cancel(object? sender, RoutedEventArgs e) => Close();

    private void Apply(object? sender, RoutedEventArgs e)
    {
        try
        {
            host.Configure(model.Build(host.Settings));
            Close();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            model.Error = ex.Message;
        }
    }
}
