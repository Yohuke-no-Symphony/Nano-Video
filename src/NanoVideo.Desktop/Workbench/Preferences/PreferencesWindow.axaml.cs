using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class PreferencesWindow : Window
{
    private readonly StudioHost host;
    private readonly PreferencesViewModel model;
    private Key? captured;
    private bool closing;
    internal McpSettingsViewModel Mcp { get; }

    public PreferencesWindow(StudioHost host, IReadOnlyList<WorkbenchAction>? commands = null,
        IMcpSettingsService? mcpService = null)
    {
        this.host = host;
        InitializeComponent();
        WindowHeader.Attach(this);
        Mcp = new(mcpService ?? host.Automation, host.DirectoryPath);
        McpView.Initialize(Mcp, this);
        Closing += OnClosing;
        Closed += (_, _) => Mcp.Dispose();
        IndexSettings();
        DataContext = model = new(host.Settings, commands ?? WorkbenchCommandCatalog.Actions, destinations.Keys);
        model.PropertyChanged += SearchChanged;
        model.Rendering.PropertyChanged += SearchChanged;
        Mcp.PropertyChanged += SearchChanged;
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
                ClearHighlight();
            }
        };
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (!Mcp.NeedsFlush)
        {
            return;
        }
        args.Cancel = true;
        if (closing)
        {
            return;
        }
        closing = true;
        var saved = await Mcp.FlushAsync();
        closing = false;
        if (saved && !Mcp.NeedsFlush)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(Close);
        }
        else
        {
            Pages.SelectedItem = McpTab;
        }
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
            if (e.Key == Key.F && e.KeyModifiers == ShortcutMap.PrimaryModifier)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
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
