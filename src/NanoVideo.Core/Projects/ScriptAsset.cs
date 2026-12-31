using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Projects;

public sealed record ScriptAsset(Guid Id, string Kind, string Label, string Source, NodePort[] Ports)
{
    public const string EDITOR_DIRECTORY = "Assets/Editor";

    public string? Path { get; init; }
    public string? MenuPath { get; init; }
    public string? TypeName { get; init; }
    public string? SourceHash { get; init; }
    public bool Missing { get; init; }

    [JsonIgnore]
    public bool IsEditorOnly => Kind != "Shader" && Path?.Replace('\\', '/').StartsWith(EDITOR_DIRECTORY + "/",
        StringComparison.OrdinalIgnoreCase) == true;

    [JsonIgnore]
    public bool IsNode => !Missing && (Kind == "Shader" || !string.IsNullOrWhiteSpace(MenuPath) ||
        Path is null && !IsFullSource(Source));

    public static bool IsFullSource(string text) =>
        Regex.IsMatch(text, @"(?m)^\s*(?:using\s+[\w.]+\s*;|namespace\s+|(?:\[[^\r\n]*?\]\s*)*(?:(?:public|private|internal|abstract|partial|static|sealed|readonly|unsafe|file)\s+)*(?:interface|class|record|enum|struct|delegate)\s+)", RegexOptions.NonBacktracking);

    public VisualNode AsNode() => new(Id, Kind, Label, 0, 0) { ScriptId = Id, Source = Source, Ports = [.. Ports] };
}
