using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class PreferencesWindow
{
    private readonly Dictionary<PreferenceSearchResult, (TabItem Page, Control Target)> destinations = [];
    private Control? activeTarget;
    private Control? highlighted;

    private void IndexSettings()
    {
        void AddPage(TabItem page, string category, params (string? Section, string Key, Control Target)[] fields)
        {
            foreach (var (section, key, target) in fields)
            {
                destinations.Add(new(category, key, section), (page, target));
            }
        }

        AddPage(GeneralTab, "General",
            ("WorkspaceGroup", "UiLanguage", LanguageSelector),
            ("WorkspaceGroup", "Workspace", WorkspaceInput),
            ("SaveAndBackup", "AutoSave", AutoSaveInput),
            ("SaveAndBackup", "Backup", BackupInput),
            ("SaveAndBackup", "Keep", KeepInput),
            ("Assets", "RefreshMode", RefreshSelector),
            ("Assets", "ShowFileExtensions", ShowFileExtensions),
            (null, "Tasks.Limit", TasksInput));
        AddPage(ToolsTab, "Tools",
            ("ScriptEditor", "OpenScripts", ScriptsSelector),
            ("ScriptEditor", "Ide", EditorSelector),
            ("ScriptEditor", "EditorLocation", EditorInput));
        AddPage(ShortcutsTab, "Shortcuts",
            (null, "Filter", CommandFilter));
        AddPage(McpTab, "MCP",
            ("Settings.McpService", "Settings.McpEnabled", McpView.ServiceSwitch),
            ("Settings.McpService", "Settings.McpPort", McpView.PortInput),
            ("Settings.McpService", "Settings.McpAddress", McpView.Address),
            (null, "Settings.McpRequirements", McpView.EditorBorder),
            ("Settings.McpClients", "Settings.McpDetect", McpView.DetectClients),
            ("Settings.McpClients", "Settings.McpShowAll", McpView.ShowAll),
            ("Settings.McpClients", "Settings.McpRegister", McpView.ClientSection),
            ("Settings.McpClients", "Settings.McpInstallSkill", McpView.ClientSection));
        AddPage(RenderPipelineTab, "Settings.RenderPipeline",
            ("Settings.PreviewPlayback", "PreviewDecode", PreviewDecodeSelector),
            ("Settings.PreviewPlayback", "PreviewQuality", PreviewQualitySelector),
            ("Settings.PreviewPlayback", "PreviewFrameRate", PreviewFrameRateSelector),
            ("Settings.GpuCache", "Settings.CacheMode", GpuCacheModeSelector),
            ("Settings.GpuCache", "Settings.CacheLimit", GpuCacheSize));
    }

    private void SearchChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (activeTarget is not null && args.PropertyName is nameof(model.IsCustom)
            or nameof(model.Rendering.CustomCache) or nameof(Mcp.HasUndetected))
        {
            UpdateHighlight(activeTarget);
        }
        if (args.PropertyName == nameof(model.Results))
        {
            ClearHighlight();
            if (model.Results.Length > 0)
            {
                SearchResults.SelectedIndex = 0;
                SearchResults.ScrollIntoView(0);
            }
        }
    }

    private void ClearSearch(object? sender, RoutedEventArgs e)
    {
        model.Search = "";
        SearchBox.Focus();
    }

    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && model.Searching)
        {
            ClearSearch(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            NavigateToResult();
            e.Handled = true;
        }
        else if (sender == SearchBox && e.Key is Key.Up or Key.Down && model.Results.Length > 0)
        {
            var next = SearchResults.SelectedIndex + (e.Key == Key.Up ? -1 : 1);
            SearchResults.SelectedIndex = Math.Clamp(next, 0, model.Results.Length - 1);
            SearchResults.ScrollIntoView(SearchResults.SelectedIndex);
            e.Handled = true;
        }
    }

    private void OpenResult(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
        {
            NavigateToResult();
        }
    }

    private void NavigateToResult()
    {
        if (SearchResults.SelectedItem is not PreferenceSearchResult result)
        {
            return;
        }

        ClearHighlight();
        if (result.Command is { } command)
        {
            Pages.SelectedItem = ShortcutsTab;
            var selection = model.SelectCommand(command);
            ShortcutList.ScrollIntoView(selection);
            return;
        }

        var (page, target) = destinations[result];
        Pages.SelectedItem = page;
        activeTarget = target;
        UpdateHighlight(target);
    }

    private void UpdateHighlight(Control target)
    {
        var hint = "";
        if (target == GpuCacheSize && !model.Rendering.CustomCache)
        {
            target = GpuCacheModeSelector;
            hint = UiLanguage.Get("Settings.FindCacheLimit");
        }
        else if (target == EditorInput && !model.IsCustom)
        {
            target = EditorSelector;
            hint = UiLanguage.Get("Settings.FindEditorLocation");
        }
        else if (target == McpView.ShowAll && !Mcp.HasUndetected)
        {
            target = McpView.DetectClients;
            hint = UiLanguage.Get("Settings.FindUndetected");
        }
        if (highlighted == target)
        {
            return;
        }

        highlighted?.Classes.Remove("preference-match");
        model.SearchHint = hint;
        highlighted = target;
        target.Classes.Add("preference-match");
        Dispatcher.UIThread.Post(() =>
        {
            if (highlighted == target)
            {
                target.BringIntoView();
            }
        }, DispatcherPriority.Loaded);
    }

    private void ClearHighlight()
    {
        activeTarget = null;
        highlighted?.Classes.Remove("preference-match");
        highlighted = null;
        model.SearchHint = "";
    }
}
