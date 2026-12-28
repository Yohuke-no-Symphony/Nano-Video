using System.Text.RegularExpressions;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.CodeEditing;

internal sealed class CodeDocument
{
    private static readonly string[] shaderKeywords =
    [
        "uniform", "shader", "inputLayer", "resolution", "energy", "time", "score", "motion", "tint", "spectrum", "bandCount", "main", "eval",
        "half", "half2", "half3", "half4", "float", "float2", "float3", "float4", "int", "bool",
        "return", "if", "else", "for", "mix", "clamp", "abs", "sin", "cos", "pow", "sqrt",
        "length", "normalize", "dot", "smoothstep", "step", "fract", "exp", "min", "max"
    ];

    internal VisualNode? Node { get; private set; }
    internal ProjectScripts? Project { get; set; }
    internal string Source { get; set; } = "";
    internal bool IsShader => Node?.Kind == "Shader";
    internal bool IsDirty => Node is not null && Source != Node.Source;

    internal void Clear()
    {
        Node = null;
        Source = "";
    }

    internal void Edit(VisualNode node, bool preserveDraft = false)
    {
        Node = node;
        if (!preserveDraft)
        {
            Source = node.Source;
        }
    }

    internal VisualNode Apply(ScriptAnalysis analysis)
    {
        if (Node is null || !analysis.Success)
        {
            throw new InvalidOperationException(UiLanguage.Get("CodeFixErrors"));
        }
        var ports = IsShader
            ? ShaderPorts.Resolve(analysis.Ports, Node.Ports, Node.Ports.Where(port => port.Type != "Vector2"))
            : analysis.IsMethodBody ? Node.Ports : analysis.Ports.Select(port => port.ToNodePort()).ToArray();
        Node = Node with { Source = Source, Ports = ports };
        return Node;
    }

    internal Task<ScriptAnalysis> AnalyzeAsync(CancellationToken token)
    {
        var source = Source;
        var shader = IsShader;
        return Task.Run(() =>
        {
            if (!shader)
            {
                return ScriptLanguage.Analyze(source, token);
            }
            try
            {
                using var pass = new RuntimeEffectPass(source);
                return new ScriptAnalysis(ShaderPorts.Describe(pass), [], false);
            }
            catch (ArgumentException error)
            {
                var message = error.Message.Trim();
                var match = Regex.Match(message, @"error:\s*(\d+):\s*([^\r\n]+)");
                var line = int.TryParse(match.Groups[1].Value, out var value) ? value : 1;
                var pointer = message.Split('\n').FirstOrDefault(text => text.TrimStart().StartsWith('^'));
                var column = (pointer?.IndexOf('^') ?? 0) + 1;
                return new ScriptAnalysis([], [new("SkSL", match.Success ? match.Groups[2].Value : message, line, column, true)], false);
            }
        }, token);
    }

    internal Task<ScriptCompletion[]> CompleteAsync(int caret, CancellationToken token)
    {
        var source = Source;
        if (!IsShader)
        {
            return WithEditorModelAsync(model => model.Complete(caret, token), token);
        }
        var prefix = source[WordStart(source, caret)..caret];
        return Task.FromResult(shaderKeywords.Concat(Node!.Ports.Where(port => port.Type == "Vector2").Select(port => port.Id))
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(name => new ScriptCompletion(name, "SkSL")).ToArray());
    }

    internal Task<ScriptHighlight[]> HighlightAsync(CancellationToken token) =>
        WithEditorModelAsync(model => model.Highlight(token), token);

    private Task<T> WithEditorModelAsync<T>(Func<ScriptEditorModel, T> query, CancellationToken token)
    {
        var source = Source;
        var id = Node!.Id;
        var project = Project;
        return Task.Run(() => query(project?.GetEditorModel(id, source, token) ?? ScriptEditorModel.Create(source, token)), token);
    }

    internal static int WordStart(string source, int caret)
    {
        while (caret > 0 && (char.IsLetterOrDigit(source[caret - 1]) || source[caret - 1] == '_'))
        {
            caret--;
        }
        return caret;
    }
}
