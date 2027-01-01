using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed class AssemblyInspectorViewModel : ObservableObject
{
    private readonly ProjectDocument document;
    private readonly ProjectResource resource;
    private readonly Action<string> save;
    private JsonObject? source;

    public AssemblyInspectorViewModel(ProjectDocument document, ProjectResource resource, Action<string> save)
    {
        this.document = document;
        this.resource = resource;
        this.save = save;
        Apply = new(Commit);
        Revert = new(Restore);
        Restore();
    }

    public bool Definition => resource.Extension == ".asmdef";
    public bool InEditor => resource.Path.StartsWith(ScriptAsset.EDITOR_DIRECTORY + "/", StringComparison.OrdinalIgnoreCase);
    public RelayCommand Apply { get; }
    public RelayCommand Revert { get; }
    public AssemblyOption[] References { get; private set; } = [];
    public AssemblyOption[] Libraries { get; private set; } = [];
    public string[] Targets => References.Select(r => r.Label).ToArray();
    public string Name { get; set; } = "";
    public bool Editor
    {
        get;
        set => SetProperty(ref field, value);
    }
    public bool EnableAvalonia
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                if (value)
                {
                    Editor = true;
                }
                OnPropertyChanged(nameof(CanToggleEditor));
            }
        }
    }
    public bool CanToggleEditor => !InEditor && !EnableAvalonia;
    public bool OverrideReferences
    {
        get;
        set => SetProperty(ref field, value);
    }
    public bool AutoReferenced { get; set; }
    public int Target { get; set; } = -1;
    public string? Error
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private void Restore()
    {
        try
        {
            source = JsonNode.Parse(resource.Source) as JsonObject ?? throw new JsonException(resource.Path);
            var data = Definition ? source.Deserialize<ScriptAssemblyDefinition>() : new ScriptAssemblyDefinition();
            if (data?.Name is null || data.IncludePlatforms is null || data.References is null ||
                data.PrecompiledReferences is null || data.IncludePlatforms.Any(p => p != "Editor"))
            {
                throw new JsonException(resource.Path);
            }
            Name = data.Name;
            EnableAvalonia = data.EnableAvalonia;
            Editor = InEditor || EnableAvalonia || data.IncludePlatforms.Contains("Editor");
            OverrideReferences = data.UsesExplicitLibraries;
            AutoReferenced = data.AutoReferenced;
            var references = new List<AssemblyOption>();
            var selected = new HashSet<string>(data.References, StringComparer.OrdinalIgnoreCase);
            if (!Definition && source["reference"]?.GetValue<string>() is { } target)
            {
                selected.Add(target);
            }
            foreach (var item in document.Resources.Where(r => r.Extension == ".asmdef" && !r.Missing && r.Id != resource.Id))
            {
                var name = JsonSerializer.Deserialize<ScriptAssemblyDefinition>(item.Source)?.Name;
                var value = $"GUID:{item.Id:N}";
                var matches = selected.RemoveWhere(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase) ||
                    r is not null && r.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase) &&
                    Guid.TryParse(r[5..], out var guid) && guid == item.Id) > 0;
                references.Add(new(name ?? item.Name, value, matches));
            }
            References = [.. references, .. selected.Select(value => new AssemblyOption(value, value, true))];
            Target = Array.FindIndex(References, option => option.Selected);
            Libraries = document.Resources.Where(r => PluginLibraries.IsManaged(r) && !r.Missing).Select(r => r.Name)
                .Union(data.PrecompiledReferences, StringComparer.OrdinalIgnoreCase)
                .Select(name => new AssemblyOption(name, name, data.PrecompiledReferences.Contains(name, StringComparer.OrdinalIgnoreCase))).ToArray();
            Error = null;
            OnPropertyChanged(string.Empty);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            source = null;
            Error = error.Message;
        }
    }

    private void Commit()
    {
        if (source is null)
        {
            return;
        }
        var draft = (JsonObject)source.DeepClone();
        if (Definition)
        {
            draft["name"] = Name.Trim();
            draft["references"] = JsonSerializer.SerializeToNode(References.Where(r => r.Selected).Select(r => r.Value));
            draft["autoReferenced"] = AutoReferenced;
            draft["enableAvalonia"] = EnableAvalonia;
            draft["overrideReferences"] = OverrideReferences;
            draft["includePlatforms"] = JsonSerializer.SerializeToNode<string[]>(Editor ? ["Editor"] : []);
            draft["precompiledReferences"] = JsonSerializer.SerializeToNode(Libraries.Where(r => r.Selected).Select(r => r.Value));
        }
        else if ((uint)Target < References.Length)
        {
            draft["reference"] = References[Target].Value;
        }
        else
        {
            Error = UiLanguage.Format("AssemblyInvalid", resource.Path);
            return;
        }
        var json = draft.ToJsonString(new() { WriteIndented = true });
        try
        {
            ScriptAssemblyPlan.Create(document.Scripts,
                document.Resources.Select(item => item.Id == resource.Id ? item with { Source = json } : item));
            Error = null;
            save(json);
        }
        catch (Exception error) when (error is InvalidDataException or JsonException)
        {
            Error = error.Message;
        }
    }
}
