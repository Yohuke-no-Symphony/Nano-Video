using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed record ExternalToolsSettings
{
    public string Arguments { get; init; } = "";
    public string Extensions { get; init; } = "";
    public bool IncludeShaders { get; init; } = true;
    public bool IncludeDefinitions { get; init; } = true;
    public bool IncludeExtra { get; init; } = true;
    public string Image { get; init; } = "";
    public string Video { get; init; } = "";
    public string Audio { get; init; } = "";

    public string ApplicationFor(AssetKind kind) => kind switch
    {
        AssetKind.Image => Image,
        AssetKind.Video => Video,
        AssetKind.Audio => Audio,
        _ => ""
    };

    public bool Handles(string extension) => extension.Length > 1 && Extensions
        .Split([',', ';', ' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(entry => extension.Equals("." + entry.TrimStart('*', '.'), StringComparison.OrdinalIgnoreCase));

    public bool Include(ProjectResource resource) => resource.Extension switch
    {
        ".axaml" => true,
        ".asmdef" or ".asmref" => IncludeDefinitions,
        ".hlsli" or ".hlsl" => IncludeShaders,
        _ => IncludeExtra && !PluginLibraries.IsPlugin(resource) && Handles(resource.Extension)
    };
}
