using System.Text.RegularExpressions;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class ScriptCopy
{
    private static readonly Regex fileScope = new(
        @"(?m)(?:^|;)[ \t\uFEFF]*namespace\s+@?[\w.]+\s*;", RegexOptions.NonBacktracking);
    private static readonly Regex copyScope = new(
        @"\A\s*namespace\s+(Copy[0-9a-f]{32})\s*\{", RegexOptions.NonBacktracking);

    internal static string Scope(ScriptAsset script) => copyScope.Match(script.Source).Groups[1].Value;

    internal static ScriptAsset Isolate(ScriptAsset script, string scope)
    {
        if (script.Kind == "Shader" || !ScriptAsset.IsFullSource(script.Source))
        {
            return script;
        }
        var source = script.Source;
        var declaration = fileScope.Match(source);
        if (declaration.Success)
        {
            var end = declaration.Index + declaration.Length;
            source = source[..(end - 1)] + "\n{" + source[end..] + "\n}";
        }
        return script with
        {
            Source = $"namespace {scope}\n{{\n{source}\n}}",
            TypeName = script.TypeName is { } type ? $"{scope}.{type}" : null
        };
    }
}
