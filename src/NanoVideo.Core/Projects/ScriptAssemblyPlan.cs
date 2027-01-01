using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

/// <summary>Resolves the same assembly ownership and dependencies for the IDE and the build worker.</summary>
public static class ScriptAssemblyPlan
{
    public const string DEFAULT_NAME = "NanoVideo.Project";
    private const string EDITOR_NAME = "NanoVideo.Project.Editor";
    private const string AVALONIA_NAME = "NanoVideo.Project.Avalonia";

    public static bool IsInput(ProjectResource resource) =>
        resource.Extension is ".asmdef" or ".asmref" || PluginLibraries.IsPlugin(resource);

    public static ProjectResource[] NativeLibraries(IEnumerable<ProjectResource> inputs, bool runtimeOnly)
    {
        var selected = inputs.Where(r => PluginLibraries.IsNative(r) && PluginLibraries.Matches(r) &&
            (!runtimeOnly || !InEditor(r.Path))).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var group in selected.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() > 1)
            {
                throw Invalid(string.Join(" / ", group.Select(r => r.Path)));
            }
        }
        return selected;
    }

    public static HashSet<Guid> RuntimeScripts(ProjectDocument document)
    {
        if (!document.Resources.Any(IsInput))
        {
            return document.Scripts.Where(s => !s.IsEditorOnly && s.Kind != "Shader").Select(s => s.Id).ToHashSet();
        }
        return Create(document.Scripts, document.Resources, true).SelectMany(g => g.Scripts).Select(s => s.Id).ToHashSet();
    }

    public static ScriptAssemblyGroup[] Create(IEnumerable<ScriptAsset> scripts, IEnumerable<ProjectResource> resources,
        bool runtimeOnly = false)
    {
        var inputs = resources.Where(r => IsInput(r) || r.Extension == ".axaml").ToArray();
        var comparison = StringComparer.OrdinalIgnoreCase;
        var definitions = new Dictionary<string, ScriptAssemblyDefinition>(comparison);
        var aliases = new Dictionary<Guid, string>();
        var folders = new Dictionary<string, string>(comparison);
        var definitionsByName = new Dictionary<string, Guid>(comparison);
        var folderReferences = new Dictionary<string, Guid>(comparison);
        var inputsByName = new Dictionary<string, HashSet<Guid>>(comparison);
        var editors = new HashSet<string>(comparison) { EDITOR_NAME, AVALONIA_NAME };
        var avalonia = new HashSet<string>(comparison) { AVALONIA_NAME };
        var libraries = new Dictionary<string, ProjectResource>(comparison);
        var assemblyNames = new Dictionary<string, ProjectResource>(comparison);
        foreach (var resource in inputs.Where(r => r.Extension == ".asmdef"))
        {
            var definition = JsonSerializer.Deserialize<ScriptAssemblyDefinition>(resource.Source);
            if (resource.Missing || definition is null || string.IsNullOrWhiteSpace(definition.Name) ||
                !definition.Name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '-') ||
                definition.Name is "." or ".." || definition.Name.EndsWith('.') ||
                definition.Name.Equals("nv-core", StringComparison.OrdinalIgnoreCase) ||
                definition.Name.Equals("nv-builtins", StringComparison.OrdinalIgnoreCase) ||
                definition.Name.Equals("nv-scripting", StringComparison.OrdinalIgnoreCase) ||
                definition.Name.Equals("nv-editor-markup", StringComparison.OrdinalIgnoreCase) ||
                definition.Name.StartsWith("NanoVideo.", StringComparison.OrdinalIgnoreCase) ||
                definition.Name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                definition.References is null || definition.PrecompiledReferences is null ||
                definition.IncludePlatforms is null || definition.IncludePlatforms.Any(p => p != "Editor") ||
                !definitions.TryAdd(definition.Name, definition) || !aliases.TryAdd(resource.Id, definition.Name))
            {
                throw Invalid(resource.Path);
            }
            var folder = Folder(resource.Path);
            if (!folders.TryAdd(folder, definition.Name))
            {
                throw Invalid(resource.Path);
            }
            definitionsByName.Add(definition.Name, resource.Id);
            if (definition.EnableAvalonia)
            {
                avalonia.Add(definition.Name);
            }
            if (definition.EnableAvalonia || definition.IncludePlatforms.Contains("Editor") || InEditor(resource.Path))
            {
                editors.Add(definition.Name);
            }
        }
        string Resolve(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw Invalid(".asmref");
            }
            if (value.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(value[5..], out var guid) &&
                aliases.TryGetValue(guid, out var name))
            {
                return name;
            }
            return definitions.TryGetValue(value, out var definition) ? definition.Name : throw Invalid(value);
        }
        foreach (var resource in inputs)
        {
            if (resource.Extension == ".asmref")
            {
                using var json = JsonDocument.Parse(resource.Source);
                if (resource.Missing || json.RootElement.ValueKind != JsonValueKind.Object ||
                    !json.RootElement.TryGetProperty("reference", out var value) || value.ValueKind != JsonValueKind.String ||
                    !folders.TryAdd(Folder(resource.Path), Resolve(value.GetString())))
                {
                    throw Invalid(resource.Path);
                }
                folderReferences.Add(Folder(resource.Path), resource.Id);
            }
            if (PluginLibraries.IsManaged(resource) && PluginLibraries.Matches(resource) && (!runtimeOnly || !InEditor(resource.Path)))
            {
                if (!libraries.TryAdd(resource.Name, resource))
                {
                    throw Invalid($"{libraries[resource.Name].Path} / {resource.Path}");
                }
                if (resource.Plugin?.AssemblyName is { Length: > 0 } identity && !assemblyNames.TryAdd(identity, resource))
                {
                    throw Invalid($"{assemblyNames[identity].Path} / {resource.Path}");
                }
            }
        }
        string OwnerFolder(string path)
        {
            var folder = Folder(path);
            while (folder.Length > 0 && !folders.ContainsKey(folder))
            {
                folder = Folder(folder);
            }
            return folder;
        }
        var markup = inputs.Where(r => !r.Missing && r.Extension == ".axaml")
            .ToLookup(r => folders.GetValueOrDefault(OwnerFolder(r.Path), InEditor(r.Path) ? AVALONIA_NAME : ""), comparison);
        var grouped = new Dictionary<string, List<ScriptAsset>>(comparison);
        foreach (var script in scripts.Where(s => s.Kind != "Shader"))
        {
            var folder = OwnerFolder(script.Path ?? "");
            var name = folders.GetValueOrDefault(folder) ?? (AvaloniaScript.IsTool(script) ? AVALONIA_NAME :
                script.IsEditorOnly && (folders.Count > 0 || libraries.Count > 0) ? EDITOR_NAME : DEFAULT_NAME);
            if (script.IsEditorOnly && name != DEFAULT_NAME && !editors.Contains(name))
            {
                throw Invalid(script.Path!);
            }
            if (runtimeOnly && (script.IsEditorOnly || editors.Contains(name)))
            {
                continue;
            }
            if (!grouped.TryGetValue(name, out var group))
            {
                group = [];
                grouped.Add(name, group);
                inputsByName.Add(name, []);
            }
            group.Add(script);
            if (definitionsByName.TryGetValue(name, out var definitionId))
            {
                inputsByName[name].Add(definitionId);
            }
            if (folderReferences.TryGetValue(folder, out var referenceId))
            {
                inputsByName[name].Add(referenceId);
            }
        }
        var result = new Dictionary<string, ScriptAssemblyGroup>(comparison);
        foreach (var name in grouped.Keys.Concat(definitions.Keys).Distinct(comparison))
        {
            var editor = editors.Contains(name);
            var desktop = avalonia.Contains(name);
            if (runtimeOnly && editor)
            {
                continue;
            }
            var definition = definitions.GetValueOrDefault(name);
            var references = definition is null
                ? definitions.Values.Where(d => d.AutoReferenced && (editor || !editors.Contains(d.Name)) && (desktop || !d.EnableAvalonia) &&
                    grouped.ContainsKey(d.Name)).Select(d => d.Name).ToList()
                : definition.References.Select(Resolve).Distinct(comparison).ToList();
            if ((name == EDITOR_NAME || name == AVALONIA_NAME) && grouped.ContainsKey(DEFAULT_NAME))
            {
                references.Add(DEFAULT_NAME);
            }
            if (name == AVALONIA_NAME && grouped.ContainsKey(EDITOR_NAME))
            {
                references.Add(EDITOR_NAME);
            }
            foreach (var reference in references)
            {
                if (!editor && editors.Contains(reference) || !desktop && avalonia.Contains(reference) || !grouped.ContainsKey(reference))
                {
                    throw Invalid($"{name} → {reference}");
                }
            }
            var binaries = definition?.UsesExplicitLibraries == true
                ? definition.PrecompiledReferences.Distinct(comparison).Select(file =>
                    file is not null && libraries.TryGetValue(file, out var library) &&
                        (editor || !InEditor(library.Path)) ? library : throw Invalid($"{name} → {file}")).ToArray()
                : libraries.Values.Where(library => library.Plugin?.AutoReference != false && (editor || !InEditor(library.Path)))
                    .OrderBy(library => library.Name, comparison).ToArray();
            if (grouped.TryGetValue(name, out var sources))
            {
                var views = desktop ? markup[name].ToArray() : [];
                foreach (var view in views)
                {
                    if (folderReferences.TryGetValue(OwnerFolder(view.Path), out var referenceId))
                    {
                        inputsByName[name].Add(referenceId);
                    }
                }
                result.Add(name, new(name, editor, sources.ToArray(), references.ToArray(), binaries)
                {
                    DefinitionIds = [.. inputsByName[name]],
                    EnableAvalonia = desktop,
                    AvaloniaResources = views
                });
            }
        }
        var sorted = new List<ScriptAssemblyGroup>();
        var complete = new HashSet<string>(comparison);
        while (result.Count != 0)
        {
            var next = result.Values.Where(g => g.References.All(complete.Contains)).ToArray();
            if (next.Length == 0)
            {
                throw new InvalidDataException(LanguageCatalog.Format("AssemblyCycle", string.Join(", ", result.Keys)));
            }
            foreach (var group in next)
            {
                sorted.Add(group);
                complete.Add(group.Name);
                result.Remove(group.Name);
            }
        }
        return sorted.ToArray();
    }

    private static string Folder(string path)
    {
        var index = path.LastIndexOf('/');
        return index < 0 ? "" : path[..index];
    }

    private static bool InEditor(string path) =>
        path.StartsWith(ScriptAsset.EDITOR_DIRECTORY + "/", StringComparison.OrdinalIgnoreCase);

    private static InvalidDataException Invalid(string source) =>
        new(LanguageCatalog.Format("AssemblyInvalid", source));
}
