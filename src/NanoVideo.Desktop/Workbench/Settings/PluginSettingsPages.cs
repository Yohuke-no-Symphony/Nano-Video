using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Extensions;
using NanoVideo.Desktop.Studio;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Workbench;

internal sealed class PluginSettingsPages : IDisposable
{
    private readonly List<PluginSettingsPage> pages = [];
    private readonly List<TabItem> tabs = [];
    private readonly TabControl host;
    private readonly StudioController? studio;
    private readonly bool preferences;
    private readonly Action rebuild;
    private readonly SettingsValues original;
    private SettingsValues draft;

    public PluginSettingsPages(TabControl host, StudioController? studio, bool preferences, SettingsValues values, Action rebuild)
    {
        this.host = host;
        this.studio = studio;
        this.preferences = preferences;
        this.rebuild = rebuild;
        original = draft = values;
        if (studio is not null)
        {
            studio.ProjectEditorAssembliesChanged += Reload;
            Load();
        }
    }

    private void Load()
    {
        var types = new List<Type>();
        foreach (var assembly in studio!.ProjectEditorAssemblies.Distinct())
        {
            try
            {
                types.AddRange(assembly.GetExportedTypes().Where(t => t is { IsClass: true, IsAbstract: false } &&
                    !t.ContainsGenericParameters));
            }
            catch (ReflectionTypeLoadException error)
            {
                types.AddRange(error.Types.OfType<Type>().Where(t => t.IsPublic));
            }
        }
        var controls = types.Where(t => typeof(Control).IsAssignableFrom(t) &&
            t.IsDefined(typeof(SettingsEditorAttribute), false)).ToArray();
        var owners = new Dictionary<string, Type>(StringComparer.Ordinal);
        var locations = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            try
            {
                var project = preferences ? null : type.GetCustomAttribute<ProjectSettingsAttribute>();
                var user = preferences ? type.GetCustomAttribute<PreferencesAttribute>() : null;
                var path = user?.Path ?? project?.Path;
                if (path is null)
                {
                    continue;
                }
                path = string.Join('/', path.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                ArgumentException.ThrowIfNullOrWhiteSpace(path);
                var id = user?.Id ?? project?.Id ?? type.FullName!;
                ArgumentException.ThrowIfNullOrWhiteSpace(id);
                if (owners.TryGetValue(id, out var owner))
                {
                    throw new InvalidDataException(UiLanguage.Format("Settings.Duplicate", id,
                        owner.AssemblyQualifiedName!, type.AssemblyQualifiedName!));
                }
                if (locations.TryGetValue(path, out var other))
                {
                    throw new InvalidDataException(UiLanguage.Format("Settings.DuplicatePath", path,
                        other.AssemblyQualifiedName!, type.AssemblyQualifiedName!));
                }
                var page = new PluginSettingsPage(type, id, path, user?.Keywords ?? project!.Keywords, draft, controls, studio);
                owners.Add(id, type);
                locations.Add(path, type);
                pages.Add(page);
                tabs.Add(page.Tab);
            }
            catch (Exception error)
            {
                // A broken third-party page must leave the built-in recovery tools usable.
                var diagnostic = InspectorRow.Description(error.GetBaseException().Message);
                diagnostic.Margin = new(22, 18);
                tabs.Add(new() { Header = type.FullName, Content = diagnostic });
            }
        }
        foreach (var tab in tabs)
        {
            host.Items.Add(tab);
        }
    }

    public void Index(SettingsNavigation navigation,
        Dictionary<PreferenceSearchResult, (TabItem Page, Control Target)> index)
    {
        foreach (var tab in tabs)
        {
            var page = pages.FirstOrDefault(item => item.Tab == tab);
            var path = tab.Header!.ToString()!;
            navigation.Add(tab, path, literal: true);
            index[new(path, path.Split('/')[^1], Literal: true, Keywords: page?.Keywords)] = (tab, (Control)tab.Content!);
            if (page is null)
            {
                continue;
            }
            foreach (var (name, control) in page.Fields)
            {
                index[new(path, name, Literal: true)] = (tab, control);
            }
        }
    }

    public void Focus(string? typeName)
    {
        if (typeName is not null && pages.Find(page => page.TypeName == typeName) is { } page)
        {
            host.SelectedItem = page.Tab;
        }
    }

    public SettingsValues Apply(SettingsValues values)
    {
        var updated = draft;
        foreach (var page in pages)
        {
            updated = page.Apply(updated);
        }
        foreach (var (id, data) in updated.Pages)
        {
            if (original.Pages.TryGetValue(id, out var before) && before.Equals(data))
            {
                continue;
            }
            var merged = values.Pages.TryGetValue(id, out var existing)
                ? JsonObject.Create(existing)! : new JsonObject();
            foreach (var field in data.EnumerateObject())
            {
                if (before.ValueKind != JsonValueKind.Object || !before.TryGetProperty(field.Name, out var old) ||
                    !JsonElement.DeepEquals(old, field.Value))
                {
                    merged[field.Name] = JsonNode.Parse(field.Value.GetRawText());
                }
            }
            values = values.Set(id, JsonSerializer.SerializeToElement(merged));
        }
        return values;
    }

    private void Reload()
    {
        var current = pages.Find(page => page.Tab == host.SelectedItem)?.Id;
        if (studio!.ProjectEditorAssemblies.Count == 0)
        {
            Clear();
            draft = original;
            rebuild();
            return;
        }
        foreach (var page in pages)
        {
            try
            {
                draft = page.Apply(draft);
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning(error.Message);
            }
        }
        Clear();
        Load();
        rebuild();
        if (pages.Find(page => page.Id == current) is { } restored)
        {
            host.SelectedItem = restored.Tab;
        }
    }

    private void Clear()
    {
        foreach (var tab in tabs)
        {
            host.Items.Remove(tab);
        }
        foreach (var page in pages)
        {
            page.Dispose();
        }
        pages.Clear();
        tabs.Clear();
    }

    public void Dispose()
    {
        if (studio is not null)
        {
            studio.ProjectEditorAssembliesChanged -= Reload;
        }
        Clear();
    }
}
