namespace NanoVideo.Application.Projects;

/// <summary>Personal appearance preferences. Only user overrides are stored, independently for each theme.</summary>
public sealed record ThemeSettings
{
    public string Mode { get; init; } = "Dark";
    public Dictionary<string, string> Dark { get; init; } = [];
    public Dictionary<string, string> Light { get; init; } = [];
}
