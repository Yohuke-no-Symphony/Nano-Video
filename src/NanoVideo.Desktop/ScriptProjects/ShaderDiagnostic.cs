using System.Text.RegularExpressions;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

internal static class ShaderDiagnostic
{
    private static readonly Regex location = new(@"(?m)^(?<file>[^\r\n]*?):(?<line>\d+):(?<column>\d+):\s*(?:fatal )?error:\s*(?<text>[^\r\n]+)");

    public static ScriptDiagnostic Parse(string message, ScriptAsset? asset = null, ProjectResource[]? resources = null,
        IReadOnlyList<ScriptAsset>? scripts = null)
    {
        var match = location.Match(message);
        var file = match.Groups["file"].Value.Replace('\\', '/');
        var include = resources?.FirstOrDefault(r => r.Extension == ".hlsli" && r.Path == file);
        asset = scripts?.FirstOrDefault(item => item.Kind == "Shader" &&
            (file == $"script-{item.Id:N}.hlsl" || file.Length != 0 && item.Path == file)) ?? asset;
        return new("HLSL", match.Success ? match.Groups["text"].Value : message,
            int.TryParse(match.Groups["line"].Value, out var line) ? line : 1,
            int.TryParse(match.Groups["column"].Value, out var column) ? column : 1, true)
        {
            ScriptId = include?.Id ?? asset?.Id,
            FilePath = include?.Path ?? asset?.Path ?? (asset is null ? null : $"{asset.Label}.hlsl")
        };
    }
}
