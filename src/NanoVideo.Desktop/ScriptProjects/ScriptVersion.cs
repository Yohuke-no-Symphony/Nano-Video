using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed record ScriptVersion(ScriptAsset[] Scripts, ScriptDiagnostic[] Errors, ProjectScripts Build)
{
    internal bool Success => !Errors.Any(e => e.IsError);

    internal static ScriptVersion Compile(ScriptAsset[] scripts, CancellationToken token = default)
    {
        var build = ProjectScripts.Compile(scripts, token);
        var errors = build.Diagnostics.ToList();
        var result = build.Scripts.ToArray();
        for (var index = 0; index < result.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var item = result[index];
            if (item.Kind != "Shader")
            {
                continue;
            }
            try
            {
                if (item.Missing)
                {
                    throw new ArgumentException(UiLanguage.Get("MissingSource"));
                }
                using var pass = new RuntimeEffectPass(item.Source);
                var ports = NodeCatalog.Create("Shader", 0, 0).Ports.Select(port =>
                    item.Ports.FirstOrDefault(existing => existing.Id == port.Id && existing.Type == port.Type &&
                        existing.IsOutput == port.IsOutput) is { Name.Length: > 0 } existing
                        ? port with { Name = existing.Name } : port).ToArray();
                result[index] = item with { Ports = ports };
            }
            catch (ArgumentException error)
            {
                var match = System.Text.RegularExpressions.Regex.Match(error.Message, @"error:\s*(\d+):\s*([^\r\n]+)");
                errors.Add(new("SkSL", match.Success ? match.Groups[2].Value : error.Message,
                    int.TryParse(match.Groups[1].Value, out var line) ? line : 1, 1, true)
                {
                    ScriptId = item.Id, FilePath = item.Path ?? $"{item.Label}.sksl"
                });
            }
        }
        return new(result, errors.ToArray(), build);
    }

    internal ScriptAnalysis ForEditor(Guid id)
    {
        var asset = Scripts.Single(s => s.Id == id);
        var ports = asset.MenuPath is null ? [] : Build.Analysis(id).Ports;
        return new(ports, Errors.OrderByDescending(d => d.ScriptId == id).ToArray(), false);
    }

    internal bool Matches(ScriptAsset[] scripts) => scripts.Length == Scripts.Length &&
        Scripts.Zip(scripts).All(pair => pair.First.Id == pair.Second.Id && pair.First.Source == pair.Second.Source &&
            pair.First.Path == pair.Second.Path && pair.First.Missing == pair.Second.Missing);
}
