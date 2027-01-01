using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ProjectSettingsWindow : Window
{
    private readonly ProjectSettingsViewModel model;
    private readonly Func<ProjectDocument> current;
    private readonly StudioController? studio;
    private readonly SettingsNavigation navigation;
    private readonly PluginSettingsPages pluginPages;
    private readonly Dictionary<PreferenceSearchResult, (TabItem Page, Control Target)> destinations = [];
    private readonly Dictionary<string, (TabItem Tab, StackPanel Body)> imports = [];
    private Control? highlighted;

    internal ProjectSettingsWindow(Func<ProjectDocument> current, StudioController? studio = null, string? typeName = null)
    {
        this.current = current;
        this.studio = studio;
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model = new(current());
        navigation = new(Categories, Pages);
        foreach (var (kind, draft) in model.Imports)
        {
            var key = kind switch
            {
                AssetKind.Image => "AssetImages",
                AssetKind.Video => "AssetVideos",
                _ => "AssetAudio"
            };
            var body = new StackPanel { Margin = new(22, 18), Spacing = 10 };
            var title = new ContentControl { Classes = { "section" } };
            UiLanguage.Resource(key).Bind(title, ContentControl.ContentProperty);
            body.Children.Add(title);
            StudioController.AddImportFields(body, kind, draft, () => model.Error = "");
            var tab = new TabItem { Header = key, Content = new ScrollViewer { Content = body } };
            imports.Add(key, (tab, body));
            Pages.Items.Add(tab);
        }
        pluginPages = new(Pages, studio, false, current().Settings, IndexSettings);
        IndexSettings();
        pluginPages.Focus(typeName);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.Search))
            {
                Search();
            }
        };
        Pages.SelectionChanged += (_, args) =>
        {
            if (args.Source == Pages)
            {
                ClearHighlight();
            }
        };
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.F && args.KeyModifiers == ShortcutMap.PrimaryModifier)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                args.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        Opened += (_, _) => UiLanguage.Changed += IndexSettings;
        Closed += (_, _) =>
        {
            UiLanguage.Changed -= IndexSettings;
            pluginPages.Dispose();
        };
    }

    private void IndexSettings()
    {
        navigation.Clear();
        destinations.Clear();
        navigation.Add(GeneralTab, "General");
        destinations[new("General", "ProjectName")] = (GeneralTab, NameField);
        destinations[new("General", "ScriptNamespace")] = (GeneralTab, NamespaceField);
        navigation.Add(ClipTab, "Timeline/Settings.Clips");
        destinations[new("Timeline/Settings.Clips", "Settings.StillSeconds")] = (ClipTab, ImageLength);
        destinations[new("Timeline/Settings.Clips", "Settings.TransitionSeconds")] = (ClipTab, TransitionLength);
        foreach (var (key, (tab, body)) in imports)
        {
            var path = "Settings.Import/" + key;
            navigation.Add(tab, path);
            foreach (var field in body.Children.OfType<InspectorRow>())
            {
                if (field.Editor?.Name is { } name)
                {
                    destinations[new(path, "MediaSettings" + name["Media".Length..])] = (tab, field.Editor);
                }
            }
        }
        Overview(AssembliesTab, Assemblies, "AssemblyDefinition", r => r.Extension is ".asmdef" or ".asmref");
        Overview(PluginsTab, Plugins, "Settings.Plugins", PluginLibraries.IsPlugin);
        pluginPages.Index(navigation, destinations);
        navigation.Select(Pages.SelectedItem as TabItem ?? GeneralTab);
        Search();
    }

    private void Overview(TabItem tab, StackPanel list, string key, Func<ProjectResource, bool> filter)
    {
        var path = "Settings.Scripting/" + key;
        navigation.Add(tab, path);
        list.Children.Clear();
        list.Children.Add(new ContentControl { Classes = { "section" }, Content = UiLanguage.Get(key) });
        if (studio?.ProjectEditorError is { } error)
        {
            list.Children.Add(InspectorRow.Description(error));
        }
        destinations[new(path, key)] = (tab, list);
        foreach (var resource in current().Resources.Where(filter).OrderBy(r => r.Path))
        {
            var label = resource.Path;
            if (PluginLibraries.IsPlugin(resource))
            {
                var status = resource.Missing ? "Missing" : resource.Plugin?.BinaryCpu == "Unknown" ? "Plugin.Invalid"
                    : studio?.IsPluginPendingRestart(resource.Id) == true ? "Plugin.Restart"
                    : PluginLibraries.Matches(resource) ? "Settings.Compatible" : "Settings.Skipped";
                var type = PluginLibraries.IsManaged(resource) ? "Settings.Managed" : "Settings.Native";
                label += $"  ·  {UiLanguage.Get(type)} {resource.Plugin?.Version}  ·  {UiLanguage.Get(status)}";
                if (resource.Plugin is { } metadata)
                {
                    var any = UiLanguage.Get("Plugin.Any");
                    var system = metadata.OperatingSystem == "Any" ? any : metadata.OperatingSystem;
                    var cpu = metadata.Cpu == "Any" ? any : metadata.Cpu;
                    label += $"  ·  {system} / {cpu}";
                }
            }
            var link = new Button
            {
                Content = new TextBlock { Text = label, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                IsEnabled = studio is not null
            };
            link.Click += (_, _) => studio?.InspectSettingsResource(resource.Id);
            list.Children.Add(link);
            destinations[new(path, key, Keywords: label, Label: resource.Name)] = (tab, link);
        }
        if (list.Children.Count == 1)
        {
            list.Children.Add(InspectorRow.Description(UiLanguage.Get("NoMatches")));
        }
    }

    private void ClearHighlight()
    {
        highlighted?.Classes.Remove("preference-match");
        highlighted = null;
    }

    private void Search()
    {
        ClearHighlight();
        var query = model.Search?.Trim() ?? "";
        model.Results = query.Length == 0 ? [] : destinations.Keys.Where(item => item.Matches(query))
            .OrderByDescending(item => item.Title.Equals(query, StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(item => item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        if (model.Results.Length > 0)
        {
            SearchResults.SelectedIndex = 0;
            SearchResults.ScrollIntoView(0);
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
            Navigate();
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
            Navigate();
        }
    }

    private void Navigate()
    {
        if (SearchResults.SelectedItem is PreferenceSearchResult result && destinations.TryGetValue(result, out var link))
        {
            ClearHighlight();
            Pages.SelectedItem = link.Page;
            highlighted = link.Target;
            highlighted.Classes.Add("preference-match");
            Dispatcher.UIThread.Post(() => highlighted?.BringIntoView(), DispatcherPriority.Loaded);
        }
    }

    private void Apply(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (model.Build(current()) is { } document)
            {
                Close(document with { Settings = pluginPages.Apply(document.Settings) });
            }
        }
        catch (Exception error)
        {
            model.Error = error.GetBaseException().Message;
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close();
}
