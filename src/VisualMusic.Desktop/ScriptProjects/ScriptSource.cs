using VisualMusic.Core.Projects;
using VisualMusic.Graph;
using VisualMusic.Rendering;
using VisualMusic.Scripting;

namespace VisualMusic.Desktop.ScriptProjects;

internal static class ScriptSource
{
    internal static string Extension(string kind) => kind switch
    {
        "Shader" => ".sksl",
        "Code" or "Draw" => ".cs",
        _ => throw new InvalidDataException($"不支持的脚本类型 {kind}。")
    };

    internal static string Encode(ScriptAsset script) =>
        script.Kind == "Shader" || script.Path is not null || ScriptAsset.IsFullSource(script.Source)
            ? script.Source : ScriptFile.Wrap(script.Source, script.Kind, script.Id);

    internal static ScriptAsset Decode(string path, string text, string? kind = null, ScriptAsset? existing = null)
    {
        try
        {
            return Parse(path, text, kind, existing);
        }
        catch (Exception error) when (error is ArgumentException or InvalidDataException)
        {
            throw new InvalidDataException($"脚本「{existing?.Label ?? Path.GetFileName(path)}」无效。{error.Message}", error);
        }
    }

    private static ScriptAsset Parse(string path, string text, string? kind, ScriptAsset? existing)
    {
        var id = existing?.Id ?? Guid.NewGuid();
        var label = existing?.Label ?? Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (kind is not null && extension != Extension(kind))
        {
            throw new InvalidDataException($"脚本类型 {kind} 应使用 {Extension(kind)} 扩展名。");
        }
        if (extension == ".sksl")
        {
            using var effect = new RuntimeEffectPass(text);
            return new(id, "Shader", label, text, existing?.Ports ?? NodeCatalog.Create("Shader", 0, 0).Ports);
        }
        if (extension != ".cs")
        {
            throw new InvalidDataException("请选择 .cs 或 .sksl 文件。");
        }
        if (ScriptAsset.IsFullSource(text) && !text.StartsWith("namespace VisualMusic.Scripts.", StringComparison.Ordinal) &&
            (text.Contains("NodeMenu", StringComparison.Ordinal) || !text.Contains("[Output(", StringComparison.Ordinal)))
        {
            var item = new ScriptAsset(id, kind ?? "Code", label, text, []);
            var compiled = ProjectScripts.Compile([item]);
            var script = compiled.Scripts[0];
            return script with { Kind = kind ?? (script.Ports.Any(p => p.IsOutput && p.Type == "Layer") ? "Draw" : "Code") };
        }
        var (source, declaredKind) = ScriptFile.Unwrap(text);
        var analysis = ScriptLanguage.Analyze(source);
        if (analysis.Diagnostics.FirstOrDefault(item => item.IsError) is { } error)
        {
            throw new InvalidDataException($"第 {error.Line} 行第 {error.Column} 列 {error.Id} {error.Message}");
        }
        kind ??= declaredKind ?? (analysis.Ports.Any(p => p.IsOutput && p.Type == "Layer") ? "Draw" : "Code");
        var ports = analysis.IsMethodBody
            ? NodeCatalog.Create(kind, 0, 0).Ports
            : analysis.Ports.Select(port => port.ToNodePort()).ToArray();
        return new(id, kind, label, source, ports);
    }
}
