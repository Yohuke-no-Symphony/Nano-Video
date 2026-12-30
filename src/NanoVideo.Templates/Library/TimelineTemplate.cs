using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Library;

/// <summary>The template's active timeline and the assets needed to edit it independently.</summary>
public sealed class TimelineTemplate
{
    private readonly ProjectFile package;

    internal TimelineTemplate(ProjectFile package)
    {
        this.package = package;
    }

    public bool HasCode => package.Document.Scripts.Length > 0;

    /// <summary>Adds and saves a timeline in the current project and returns the project with that timeline active.</summary>
    public ProjectFile CreateTimeline(ProjectFile target, string folder = "Assets")
    {
        var source = package.Document;
        var current = TimelineFiles.Prepare(target).Document;
        var name = AvailableName(target, current, folder);
        var timeline = TimelineFiles.Create(current, name, folder: folder);
        var assetIds = LibraryResources.NewIds(source);
        var definitions = new GroupInstantiation(source, assetIds);
        var next = definitions.ImportTimeline(target with { Document = timeline });
        var binaries = new Dictionary<Guid, string>();
        foreach (var asset in source.Assets)
        {
            var path = AssetCatalog.Resolve(package, asset);
            if (AssetCatalog.Classify(path) != asset.Kind)
            {
                throw new InvalidDataException(LanguageCatalog.Get("AssetRelinkTypeMismatch"));
            }
            binaries.Add(assetIds[asset.Id], path);
        }
        foreach (var item in source.Resources.Where(item => !item.IsText))
        {
            binaries.Add(assetIds[item.Id], AssetDisk.Resolve(package.DirectoryPath, item.Path));
        }
        var file = target with { Document = next };
        using var plan = ProjectWritePlan.PrepareTemplate(file, assetIds, binaries);
        return plan.Commit();
    }

    private string AvailableName(ProjectFile file, ProjectDocument document, string folder)
    {
        var names = document.Timelines.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = package.Document.Name;
        for (var suffix = 2; ; suffix++)
        {
            var path = TimelineFiles.RelativeName(folder, name, ".nvtimeline");
            var destination = TimelineFiles.Resolve(file.DirectoryPath, path, ".nvtimeline");
            if (!names.Contains(name) && !Path.Exists(destination) && !Path.Exists(destination + ".meta"))
            {
                return name;
            }
            name = $"{package.Document.Name} {suffix}";
        }
    }
}
