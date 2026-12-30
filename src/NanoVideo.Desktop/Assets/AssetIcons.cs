using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Assets;

internal static class AssetIcons
{
    public static string Media(ProjectAsset asset, SourceStreams streams = SourceStreams.All) => asset.Kind switch
    {
        AssetKind.Video when streams == SourceStreams.VideoOnly => "Screen",
        AssetKind.Video when streams == SourceStreams.AudioOnly => "Audio",
        AssetKind.Midi when Path.GetExtension(asset.Path).Equals(".json", StringComparison.OrdinalIgnoreCase) => "Note",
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
            yield return (resource.Id, resource.Path, AssetTreeRow.ResourceType(resource.Extension));
        }
    }
}
