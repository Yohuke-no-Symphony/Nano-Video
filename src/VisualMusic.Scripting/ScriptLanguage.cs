using System.Globalization;
using VisualMusic.Core.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace VisualMusic.Scripting;

public static class ScriptLanguage
{
    private const string INPUT = """
        [Input("energy", "能量", 1)]
        public double Energy { get; set; }
        """;
    private const string NUMBER = """
        [Output("value", "结果")]
        public double Value { get; set; }
        """;
    private const string LAYER = """
        [Output("layer", "图层")]
        public DrawCommand[] Layer { get; set; } = [];
        """;

    public static string CreateClass(string kind, string label, Guid id) =>
        ScriptClassSource.Upgrade(new(id, kind, label, DefaultSource(kind), []));

    public static string DefaultSource(string kind)
    {
        return kind switch
        {
            "Code" => INPUT + "\n\n" + NUMBER + "\n\n" + """
                public void Evaluate(FrameContext frame)
                {
                    Value = Energy * Energy;
                }
                """,
            "Draw" => INPUT + "\n\n" + LAYER + "\n\n" + """
                public void Evaluate(FrameContext frame)
                {
                    Layer = [new DrawCommand(240, 520, (float)(1440 * Energy), 40, 0xFF73D8C1)];
                }
                """,
            _ => throw new ArgumentException("只有 Code 和 Draw 节点使用 C#。", nameof(kind))
        };
    }

    public static ScriptAnalysis Analyze(string source, CancellationToken token = default)
    {
        var script = new ScriptCompilation(source, token);
        return script.Analyze(script.Compilation.GetDiagnostics(token), token);
    }

    public static ScriptCompletion[] Complete(string source, int caret, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, source.Length);
        var script = new ScriptCompilation(source, token);
        var model = script.Model;
        var position = script.PrefixLength + caret;
        var start = caret;
        while (start > 0 && SyntaxFacts.IsIdentifierPartCharacter(source[start - 1]))
        {
            start--;
        }
        var prefix = source[start..caret];
        var lookup = new Dictionary<string, string>(StringComparer.Ordinal);
        IEnumerable<ISymbol> symbols;
        if (start > 0 && source[start - 1] == '.')
        {
            var dot = model.SyntaxTree.GetRoot(token).FindToken(script.PrefixLength + start - 1);
            if (dot.Parent is not MemberAccessExpressionSyntax access)
            {
                return [];
            }
            var target = model.GetSymbolInfo(access.Expression, token).Symbol;
            var type = model.GetTypeInfo(access.Expression, token).Type;
            if (type is null)
            {
                return [];
            }
            symbols = model.LookupSymbols(position, type).Where(symbol => symbol.IsStatic == (target is INamedTypeSymbol));
        }
        else
        {
            symbols = model.LookupSymbols(position).Where(item => item is ILocalSymbol or IParameterSymbol or IPropertySymbol
                or IMethodSymbol or IFieldSymbol || item is INamedTypeSymbol && item.Name is "Math" or "MathF" or "DrawCommand"
                    or "FrameContext" or "List" or "Array" or "Enumerable" or "Convert");
            foreach (var keyword in new[] { "var", "double", "float", "return", "new", "if", "else", "for", "foreach", "Input", "Output", "Range" })
            {
                lookup[keyword] = keyword;
            }
        }
        foreach (var symbol in symbols)
        {
            token.ThrowIfCancellationRequested();
            if (symbol.CanBeReferencedByName && !lookup.ContainsKey(symbol.Name))
            {
                lookup.Add(symbol.Name, symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            }
        }
        return lookup.Where(pair => pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new ScriptCompletion(pair.Key, pair.Value)).ToArray();
    }

    public static string ExpandMethodBody(string source, string kind)
    {
        var draw = kind == "Draw";
        var result = draw
            ? "Layer = result is DrawCommand command ? [command] : ((IEnumerable<DrawCommand>)result).ToArray();"
            : "Value = Convert.ToDouble(result);";
        return INPUT + "\n\n" + (draw ? LAYER : NUMBER) + "\n\n" + $$"""
            public void Evaluate(FrameContext frame)
            {
                var result = Run(frame, Energy);
                {{result}}
            }

            private static object Run(FrameContext frame, double energy)
            {
            {{source}}
            }
            """;
    }

    public static string AddPort(string source, bool isOutput, bool layer = false, bool series = false)
    {
        if (series && (isOutput || layer))
        {
            throw new ArgumentException("序列只能作为输入端口。", nameof(series));
        }
        var script = new ScriptCompilation(source);
        var names = script.Properties.Select(property => property.Identifier.ValueText).ToHashSet();
        var (stem, title, type) = (series, layer, isOutput) switch
        {
            (true, _, _) => ("Series", "序列", "float[]"),
            (_, true, _) => ("Drawing", "图层", "DrawCommand[]"),
            (_, _, true) => ("Output", "输出", "double"),
            _ => ("Input", "输入", "double")
        };
        var number = 1;
        while (names.Contains(stem + number))
        {
            number++;
        }
        var member = stem + number;
        var id = Guid.NewGuid().ToString("N");
        var label = title + number;
        var initial = layer || series ? " = [];" : "";
        var declaration = $"[{(isOutput ? "Output" : "Input")}(\"{id}\", \"{label}\")]\npublic {type} {member} {{ get; set; }}{initial}\n\n";
        return script.ClassStart is { } start
            ? source.Insert(start, "\n    " + declaration.TrimEnd().Replace("\n", "\n    ") + "\n")
            : declaration + source;
    }

    public static string ChangePort(string source, ScriptPort port, bool remove = false)
    {
        var script = new ScriptCompilation(source);
        var property = script.Properties.Single(item => item.Identifier.ValueText == port.Member);
        var attributes = script.Model.GetDeclaredSymbol(property)!.GetAttributes();
        var sourceText = SourceText.From(source);
        TextSpan InSource(TextSpan span) => new(span.Start - script.PrefixLength, span.Length);
        if (remove)
        {
            return sourceText.WithChanges(new TextChange(InSource(property.Span), "")).ToString();
        }

        static string Literal(string value) => SymbolDisplay.FormatLiteral(value, true);
        static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        var changes = new List<TextChange>();
        var range = port.IsNumericInput && port.Minimum is { } min && port.Maximum is { } max
            ? $"Range({Number(min)}, {Number(max)})" : "";
        var hasRange = false;
        foreach (var attribute in attributes)
        {
            if (attribute.ApplicationSyntaxReference?.GetSyntax() is not AttributeSyntax syntax)
            {
                continue;
            }
            var name = attribute.AttributeClass?.ToDisplayString();
            if (name == typeof(RangeAttribute).FullName)
            {
                hasRange = true;
                if (range.Length == 0 && syntax.Parent is AttributeListSyntax list)
                {
                    // 同一括号中的 Input 可能也在改名。只删除 Range 和相邻逗号，避免重叠替换。
                    var index = list.Attributes.IndexOf(syntax);
                    var removed = list.Attributes.Count == 1 ? list.Span
                        : index == 0 ? TextSpan.FromBounds(syntax.SpanStart, list.Attributes[1].SpanStart)
                        : TextSpan.FromBounds(list.Attributes[index - 1].Span.End, syntax.Span.End);
                    changes.Add(new(InSource(removed), ""));
                }
                else
                {
                    changes.Add(new(InSource(syntax.Span), range));
                }
            }
            if (name == typeof(InputAttribute).FullName || name == typeof(OutputAttribute).FullName)
            {
                var args = port.IsNumericInput ? ", " + Number(port.DefaultValue) : "";
                var replacement = $"{(port.IsOutput ? "Output" : "Input")}({Literal(port.Id)}, {Literal(port.Name)}{args})";
                changes.Add(new(InSource(syntax.Span), replacement));
            }
        }
        if (!hasRange && range.Length != 0)
        {
            changes.Add(new(new TextSpan(property.SpanStart - script.PrefixLength, 0), $"[{range}]\n"));
        }
        return sourceText.WithChanges(changes).ToString();
    }
}
