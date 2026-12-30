using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public static class ScriptClassSource
{
    public const string DEFAULT_NAMESPACE = "NanoVideo.ProjectScripts";

    private static readonly JsonSerializerOptions options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // Legacy generated scripts used the original Chinese menu path, independent of the active language.
    private static readonly Regex generatedClass = new(
        """\A(?:\s*using [\w.]+;)*\s*namespace (?<space>NanoVideo\.ProjectScripts(?:\.Id[0-9a-fA-F]{32}|\.Copy\d+)?);""" +
        $$"""\s*\[NodeMenu\("(?:Project Scripts|{{Regex.Escape(LanguageCatalog.DefaultText("NodeProjectScripts"))}})/[^\r\n]*"\)\]""" +
        """\s*public sealed class @?(?<name>\w+)""",
        RegexOptions.NonBacktracking);

    public static bool IsGenerated(string source) => generatedClass.IsMatch(source);

    /// <summary>Assign independent types to legacy snippets and imported template copies. Keep saved source files intact.</summary>
    public static string[] UpgradeForProject(IReadOnlyList<ScriptAsset> scripts)
    {
        var sources = scripts.Select(script => Upgrade(script)).ToArray();
        if (scripts.All(script => script.Path is not null || script.Kind == "Shader"))
        {
            return sources;
        }
        var reserved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var script in scripts)
        {
            if (script.Path is null || script.Kind == "Shader")
            {
                continue;
            }
            if (script.TypeName is { } type)
            {
                reserved.Add(type);
                continue;
            }
            var declaration = generatedClass.Match(script.Source);
            if (declaration.Success)
            {
                reserved.Add($"{declaration.Groups["space"].Value}.{declaration.Groups["name"].Value}");
            }
        }
        for (var i = 0; i < scripts.Count; i++)
        {
            if (scripts[i].Path is not null || scripts[i].Kind == "Shader")
            {
                continue;
            }
            var declaration = generatedClass.Match(sources[i]);
            if (!declaration.Success)
            {
                continue;
            }
            var space = declaration.Groups["space"];
            var name = declaration.Groups["name"].Value;
            var candidate = space.Value;
            for (var suffix = 2; !reserved.Add($"{candidate}.{name}"); suffix++)
            {
                candidate = $"{DEFAULT_NAMESPACE}.Copy{suffix}";
            }
            if (candidate != space.Value)
            {
                sources[i] = sources[i][..space.Index] + candidate + sources[i][(space.Index + space.Length)..];
            }
        }
        return sources;
    }

    /// <summary>Wraps a legacy method body or member declarations in a complete node class.</summary>
    public static string Upgrade(ScriptAsset script, string scriptNamespace = DEFAULT_NAMESPACE)
    {
        if (script.Kind == "Shader" || script.Path is not null || ScriptAsset.IsFullSource(script.Source))
        {
            return script.Source;
        }
        var body = script.Source;
        if (!Regex.IsMatch(body, @"\b(?:void\s+Evaluate\s*\(|(?:Input|Output)(?:Attribute)?\s*\()"))
        {
            var draw = script.Kind == "Draw";
            var output = draw
                ? "[Output(\"layer\", \"Layer\")]\npublic DrawCommand[] Layer { get; set; } = [];"
                : "[Output(\"value\", \"Result\")]\npublic double Value { get; set; }";
            var assign = draw
                ? "Layer = result is DrawCommand c ? [c] : ((IEnumerable<DrawCommand>)result).ToArray();"
                : "Value = Convert.ToDouble(result);";
            body = $$"""
                [Input("energy", "Energy")]
                public double Energy { get; set; }

                {{output}}

                public void Evaluate(FrameContext frame)
                {
                    var result = Run(frame, Energy);
                    {{assign}}
                }

                private static object Run(FrameContext frame, double energy)
                {
                {{body}}
                }
                """;
        }
        var className = Regex.Replace(script.Label, @"[^\p{L}\p{Nd}_]", "");
        if (className.Length == 0 || !char.IsLetter(className[0]))
        {
            className = "Script" + className;
        }
        if (char.IsLower(className[0]))
        {
            className = char.ToUpperInvariant(className[0]) + className[1..];
        }
        var menu = JsonSerializer.Serialize("Project Scripts/" + script.Label.Replace('/', '／'), options);
        return $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Projects;
            using NanoVideo.Scripting;

            namespace {{scriptNamespace}};

            [NodeMenu({{menu}})]
            public sealed class {{className}}
            {
                {{body.Replace("\n", "\n    ")}}
            }
            """;
    }
}
