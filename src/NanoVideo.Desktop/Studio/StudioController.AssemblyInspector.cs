using System.Text.Json;
using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private Control AssemblyInspector(ProjectResource resource) => new AssemblyInspectorView
    {
        DataContext = new AssemblyInspectorViewModel(Document, resource, source => SaveInspectorResource(resource, source))
    };

    private Control PluginInspector(ProjectResource resource) => new PluginInspectorView
    {
        DataContext = new PluginInspectorViewModel(resource, assets.Model.ShowsAllTypes(resource.Id),
            show => assets.Model.ShowPluginTypes(resource.Id, show),
            settings => SaveInspectorResource(resource, resource with { Plugin = settings }))
        {
            RestartRequired = IsPluginPendingRestart(resource.Id)
        }
    };

    private void CreateAssembly(bool reference)
    {
        var folder = AssetFolders.RelativePath(Document, assets.Model.CurrentFolder);
        var resources = Document.Resources.Where(item => !item.Missing && item.Extension is ".asmdef" or ".asmref").ToArray();
        if (resources.Any(item => Path.GetDirectoryName(item.Path)?.Replace('\\', '/') == folder))
        {
            throw new InvalidDataException(UiLanguage.Format("AssemblyFolderOccupied", folder));
        }
        var definitions = resources.Where(item => item.Extension == ".asmdef").ToArray();
        if (reference)
        {
            if (definitions.FirstOrDefault() is not { } first)
            {
                throw new InvalidDataException(UiLanguage.Get("AssemblyCreateFirst"));
            }
            CreateResource("Reference", ".asmref", _ =>
                JsonSerializer.Serialize(new { reference = $"GUID:{first.Id:N}" }, resourceJson));
            return;
        }
        var used = definitions.Select(item => JsonSerializer.Deserialize<ScriptAssemblyDefinition>(item.Source)?.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = "Assembly";
        for (var i = 2; used.Contains(name); i++)
        {
            name = $"Assembly{i}";
        }
        CreateResource(name, ".asmdef", _ => JsonSerializer.Serialize(new ScriptAssemblyDefinition { Name = name }, resourceJson));
    }
}
