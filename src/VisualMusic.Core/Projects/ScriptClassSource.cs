using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VisualMusic.Core.Projects;

public static class ScriptClassSource
{
    private static readonly JsonSerializerOptions options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex generatedNamespace = new(
        @"\A(?:\s*using [\w.]+;)*\s*namespace VisualMusic\.ProjectScripts\.Id([0-9a-fA-F]{32});[ \t]*\r?\n\s*\[NodeMenu\(",
        RegexOptions.NonBacktracking);

    public static bool IsGenerated(string source) => generatedNamespace.IsMatch(source);

    public static string Upgrade(ScriptAsset script)
    {
        if (script.Kind == "Shader" || script.Path is not null)
        {
            return script.Source;
        }
        if (ScriptAsset.IsFullSource(script.Source))
        {
            // 从库导入的新文件需要独立类型标识，仅替换生成模板声明中的 GUID。
            var id = generatedNamespace.Match(script.Source).Groups[1];
            return id.Success ? script.Source[..id.Index] + script.Id.ToString("N") +
                script.Source[(id.Index + id.Length)..] : script.Source;
        }
        var body = script.Source;
        if (!Regex.IsMatch(body, @"\b(?:void\s+Evaluate\s*\(|(?:Input|Output)(?:Attribute)?\s*\()"))
        {
            var draw = script.Kind == "Draw";
            var output = draw
                ? "[Output(\"layer\", \"图层\")]\npublic DrawCommand[] Layer { get; set; } = [];"
                : "[Output(\"value\", \"结果\")]\npublic double Value { get; set; }";
            var assign = draw
                ? "Layer = result is DrawCommand c ? [c] : ((IEnumerable<DrawCommand>)result).ToArray();"
                : "Value = Convert.ToDouble(result);";
            body = $$"""
                [Input("energy", "能量")]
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
        var menu = JsonSerializer.Serialize("工程脚本/" + script.Label.Replace('/', '／'), options);
        return $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using VisualMusic.Core.Frames;
            using VisualMusic.Scripting;

            namespace VisualMusic.ProjectScripts.Id{{script.Id:N}};

            [NodeMenu({{menu}})]
            public sealed class @{{className}}
            {
                {{body.Replace("\n", "\n    ")}}
            }
            """;
    }
}
