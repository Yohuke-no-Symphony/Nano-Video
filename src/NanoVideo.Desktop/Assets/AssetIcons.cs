using NanoVideo.Core.Graph;
using NanoVideo.Core.Assets;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Assets;

internal static class AssetIcons
{
    public static string ResolveIcon(ProjectFile? file, string? icon, ReferencePreviewCache previews, string fallback = "DataAsset")
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return fallback;
        }
        try
        {
            if (file is not null && file.Document.Assets.FirstOrDefault(a => a.Kind == AssetKind.Image &&
                (a.Path == icon || Guid.TryParse(icon, out var id) && a.Id == id)) is { } image)
            {
                var path = AssetCatalog.Resolve(file, image);
                if (File.Exists(path))
                {
                    return WorkbenchIcon.ImageKey(path, image.Fingerprint,
                        (size, token) => previews.ReadMediaAsync(path, image, HardwareMode.Cpu, size, token));
                }
                return fallback;
            }
            _ = WorkbenchIcon.PathData(icon);
            return icon;
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }

    public static string Media(ProjectAsset asset, SourceStreams streams = SourceStreams.All) => asset.Kind switch
    {
        AssetKind.Video when streams == SourceStreams.VideoOnly => "Screen",
        AssetKind.Video when streams == SourceStreams.AudioOnly => "Audio",
        AssetKind.Midi when Path.GetExtension(asset.Path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase) => "Note",
        _ => asset.Kind.ToString()
    };

    public static string Graph(GraphKind? kind) => kind switch
    {
        GraphKind.Generator => "Generator",
        GraphKind.Filter => "Filter",
        GraphKind.Transition => "Transition",
        GraphKind.Property => "Curve",
        GraphKind.Vfx => "Vfx",
        GraphKind.Shader => "ShaderGraph",
        GraphKind.ShaderSubgraph => "ShaderSubgraph",
        GraphKind.Script => "VisualScript",
        _ => "Graph"
    };

    public static string Script(string kind) => kind switch
    {
        "Draw" => "Draw",
        "Shader" => "Shader",
        _ => "Code"
    };

    public static IEnumerable<(Guid Id, string Path, string Icon)> ProjectFiles(ProjectDocument project)
    {
        foreach (var timeline in project.Timelines)
        {
            yield return (timeline.Id, timeline.Path, "Timeline");
        }
        foreach (var graph in project.Graphs)
        {
            yield return (graph.Id, string.IsNullOrEmpty(graph.Path) ? graph.Name : graph.Path, Graph(graph.Kind));
        }
        foreach (var script in project.Scripts)
        {
            yield return (script.Id, script.Path ?? script.Label, Script(script.Kind));
        }
        foreach (var resource in project.Resources)
        {
            var icon = RigResources.IsMask(resource) ? "RigMask" : AssetTreeRow.ResourceType(resource.Extension);
            yield return (resource.Id, resource.Path, icon);
        }
    }
}
