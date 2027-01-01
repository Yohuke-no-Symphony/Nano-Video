using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.ScriptProjects;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class PreferencesWindow : Window
{
    private readonly StudioHost host;
    private readonly PreferencesViewModel model;
    private readonly bool initialColumns;
    private readonly double initialSize;
    private readonly StudioController? studio;
    private readonly SettingsNavigation navigation;
    private readonly PluginSettingsPages pluginPages;
    private Key? captured;
    private bool closing;
    internal McpSettingsViewModel Mcp { get; }

    public PreferencesWindow(StudioHost host, IReadOnlyList<WorkbenchAction>? commands = null,
        IMcpSettingsService? mcpService = null, StudioController? studio = null, string? typeName = null)
    {
        this.host = host;
        this.studio = studio;
        InitializeComponent();
        WindowHeader.Attach(this);
        Mcp = new(mcpService ?? host.Automation, host.DirectoryPath);
        McpView.Initialize(Mcp, this);
        Closing += OnClosing;
        ThemeView.Initialize(host);
        ThemeView.Invalid += () => Pages.SelectedItem = ThemeTab;
        navigation = new(Categories, Pages);
        pluginPages = new(Pages, studio, true, host.Settings.PluginPreferences, ReloadPageIndex);
        Closed += (_, _) =>
        {
            pluginPages.Dispose();
            ThemeView.Dispose();
            Mcp.Dispose();
        };
        IndexSettings();
        DataContext = model = new(host.Settings, commands ?? WorkbenchCommandCatalog.Actions, destinations.Keys)
        {
            Solution = studio?.File is { } file ? ScriptWorkspace.SolutionPath(file) : null,
            TwoColumns = host.WindowState.ProjectTwoColumns,
            ThumbnailSize = host.WindowState.ProjectThumbnailSize > 0 ? host.WindowState.ProjectThumbnailSize : 64
        };
        initialColumns = model.TwoColumns;
        initialSize = model.ThumbnailSize;
        pluginPages.Focus(typeName);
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

    private async void Regenerate(object? sender, RoutedEventArgs e)
    {
        if (studio is null)
        {
            return;
        }
        try
        {
            model.Error = "";
            RegenerateButton.IsEnabled = false;
            await studio.RegenerateIdeAsync(this, model.Tools());
        }
        catch (Exception error)
        {
            model.Error = error.GetBaseException().Message;
        }
        finally
        {
            RegenerateButton.IsEnabled = model.HasProject;
        }
    }

    private async void BrowseApplication(object? sender, RoutedEventArgs e)
    {
        var paths = await StudioUi.Pick(this, UiLanguage.Get("Settings.Media"), false,
            OperatingSystem.IsWindows() ? "*.exe" : "*");
        if (paths.Length > 0 && sender is Button { Tag: TextBox input })
        {
            input.Text = paths[0];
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
            var settings = ThemeView.Build(model.Build(host.Settings));
            host.Configure(settings with { PluginPreferences = pluginPages.Apply(settings.PluginPreferences) });
            if (initialColumns != model.TwoColumns || initialSize != model.ThumbnailSize)
            {
                host.WindowState.SetAssetView(model.TwoColumns, model.ThumbnailSize);
            }
            Close();
        }
        catch (Exception ex)
        {
            model.Error = ex.GetBaseException().Message;
        }
    }
}
