using System.Globalization;
using System.Reflection;
using NanoVideo.Core.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public static class ScriptLanguage
{
    // Keep editor completion, worker compilation, cache keys and generated SDK projects on the same API surface.
    public static IReadOnlyList<Assembly> ReferenceAssemblies { get; } =
        [typeof(ScriptAsset).Assembly, typeof(ComponentCatalog).Assembly, typeof(ScriptLanguage).Assembly];

    private const string INPUT = """
        [Input("energy", "Energy", 1)]
        public double Energy { get; set; }
        """;
    private const string NUMBER = """
        [Output("value", "Result")]
        public double Value { get; set; }
        """;
    private const string LAYER = """
        [Output("layer", "Layer")]
        public DrawCommand[] Layer { get; set; } = [];
        """;

    /// <summary>Validates a dotted identifier for use as a file-scoped namespace.</summary>
    public static bool IsValidNamespace(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value.Split('.').All(part => SyntaxFacts.IsValidIdentifier(part) && SyntaxFacts.GetKeywordKind(part) == SyntaxKind.None);

    /// <summary>Selects an identifier suitable for both a new script's filename and its class name.</summary>
    public static string NextClassName(string kind, IEnumerable<ScriptAsset> scripts)
    {
        var stem = kind switch
        {
            "Code" => "ComputeNode",
            "Draw" => "DrawNode",
            "Component" => "FrameComponent",
            "EditorTool" => "ChapterTitles",
            _ => throw new ArgumentException(LanguageCatalog.Get("ScriptOnlyCodeAndDraw"), nameof(kind))
        };
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var script in scripts)
        {
            used.Add(script.Label);
            if (script.Path is { } path)
            {
                used.Add(Path.GetFileNameWithoutExtension(path));
            }
            if (script.Kind == "Shader" || !script.Source.Contains(stem, StringComparison.Ordinal))
            {
                continue;
            }
            var root = CSharpSyntaxTree.ParseText(script.Source).GetRoot();
            foreach (var type in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                used.Add(type.Identifier.ValueText);
            }
        }
        var name = stem;
        for (var suffix = 2; used.Contains(name); suffix++)
        {
            name = stem + suffix;
        }
        return name;
    }

    /// <summary>Creates a complete editable C# class in the project's namespace.</summary>
    public static string CreateClass(string kind, string label, Guid id, string scriptNamespace = ScriptClassSource.DEFAULT_NAMESPACE)
    {
        if (!IsValidNamespace(scriptNamespace))
        {
            throw new ArgumentException(LanguageCatalog.Get("ScriptNamespaceRequired"), nameof(scriptNamespace));
        }
        if (kind is "Component" or "EditorTool")
        {
            var className = SyntaxFacts.IsValidIdentifier(label) && SyntaxFacts.GetKeywordKind(label) == SyntaxKind.None
                ? label : NextClassName(kind, []) + "_" + id.ToString("N");
            var menu = SymbolDisplay.FormatLiteral("Project Scripts/" + label.Replace('/', '／'), true);
            if (kind == "EditorTool")
            {
                return $$"""
                    using System;
                    using System.Linq;
                    using NanoVideo.Core.Projects;
                    using NanoVideo.Core.Scripting;
                    using NanoVideo.Scripting;

                    namespace {{scriptNamespace}};

                    [EditorTool({{menu}})]
                    public sealed class {{className}}
                    {
                        public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
                        {
                            var changes = new EditorChangeSet(snapshot.Revision, snapshot.TimelineId);
                            var chapters = snapshot.Markers.Where(marker => marker.Kind == MarkerKind.Chapter)
                                .OrderBy(marker => marker.Start).ToArray();
                            if (chapters.Length == 0)
                            {
                                Debug.LogWarning("Add chapter markers to the active timeline first.");
                                return changes;
                            }

                            var track = new EditorTrackAddition(Guid.NewGuid(), "Chapter titles");
                            var titles = new EditorClipAddition[chapters.Length];
                            for (var i = 0; i < chapters.Length; i++)
                            {
                                var chapter = chapters[i];
                                var duration = i + 1 == chapters.Length ? 3 : Math.Min(3, chapters[i + 1].Start - chapter.Start);
                                var fade = new AnimationCurve(nameof(ClipTransform.Opacity),
                                [
                                    new(0, 0) { Interpolation = InterpolationKind.Smooth },
                                    new(Math.Min(.35, duration / 2), 1)
                                ]);
                                titles[i] = new(track.Id, new Clip(Guid.NewGuid(), chapter.Name, ClipKind.Text, chapter.Start, duration)
                                {
                                    Text = new(chapter.Name) { FontAssetId = DefaultFonts.SansId, FontSize = Math.Max(1, snapshot.Height * .052) },
                                    Transform = new() { Position = new(0, snapshot.Height * .30) },
                                    Curves = [fade]
                                });
                            }
                            return changes with { AddTracks = [track], AddClips = titles };
                        }
                    }
                    """;
            }
            return $$"""
                using NanoVideo.Core.Frames;
                using NanoVideo.Core.Projects;
                using NanoVideo.Core.Scripting;
                using NanoVideo.Scripting;

                namespace {{scriptNamespace}};

                [AddComponentMenu({{menu}})]
                public sealed class {{className}}
                {
                    [Input("gain", "Gain", 1), Range(0, 10)]
                    public double Gain { get; set; }

                    [Input("energy", "Energy")]
                    public double Energy { get; set; }

                    [Output("scale", "Scale")]
                    public Vector2 Scale { get; private set; }

                    public void Evaluate(FrameContext frame, ComponentInputs inputs)
                    {
                        var amount = 1 + Gain * Energy;
                        Scale = new(amount, amount);
                    }
                }
                """;
        }
        return ScriptClassSource.Upgrade(new(id, kind, label, DefaultSource(kind), []), scriptNamespace);
    }

    public static string DefaultSource(string kind)
    {
        return kind switch
        {
            "Component" => CreateClass(kind, "FrameComponent", Guid.Empty),
            "EditorTool" => CreateClass(kind, "ChapterTitles", Guid.Empty),
            "Code" => INPUT + "\n\n" + NUMBER + "\n\n" + """
                public void Evaluate(FrameContext frame)
                {
                    Value = Energy * Energy;
                }
                """,
            "Draw" => INPUT + "\n\n" + LAYER + "\n\n" + """
                public void Evaluate(FrameContext frame)
                {
                    Layer = [new DrawCommand(frame.CanvasWidth / 8f, frame.CanvasHeight * 13f / 27,
                        (float)(frame.CanvasWidth * .75 * Energy), frame.CanvasHeight / 27f, 0xFF73D8C1)];
                }
                """,
            _ => throw new ArgumentException(LanguageCatalog.Get("ScriptOnlyCodeAndDraw"), nameof(kind))
        };
    }

    public static ScriptAnalysis Analyze(string source, CancellationToken token = default)
    {
        var script = new ScriptCompilation(source, token);
        return script.Analyze(script.Compilation.GetDiagnostics(token), token);
    }

    /// <summary>Provides completion for a single script or a legacy node snippet.</summary>
    public static ScriptCompletion[] Complete(string source, int caret, CancellationToken token = default) =>
        ScriptEditorModel.Create(source, token).Complete(caret, token);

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

    public static string AddPort(string source, bool isOutput, bool layer = false, bool series = false, bool vector = false,
        int vectorDimensions = 2)
    {
        if (vector && (layer || series || vectorDimensions is not (2 or 3)))
        {
            throw new ArgumentException(LanguageCatalog.Get("ScriptPortTypes"), nameof(vector));
        }
        if (series && (isOutput || layer))
        {
            throw new ArgumentException(LanguageCatalog.Get("ScriptSeriesInputOnly"), nameof(series));
        }
        var script = new ScriptCompilation(source);
        var names = script.Properties.Select(property => property.Identifier.ValueText).ToHashSet();
        var (stem, type) = (series, layer, isOutput) switch
        {
            _ when vector => (isOutput ? "VectorOutput" : "VectorInput", vectorDimensions == 3 ? "Vector3" : "Vector2"),
            (true, _, _) => ("Series", "float[]"),
            (_, true, _) => ("Drawing", "DrawCommand[]"),
            (_, _, true) => ("Output", "double"),
            _ => ("Input", "double")
        };
        if (vector && script.ClassStart is { } position)
        {
            // Full source files may lack the vector namespace import or use a type with the same name from System.Numerics.
            var vectorType = vectorDimensions == 3 ? typeof(Vector3) : typeof(Vector2);
            type = script.Compilation.GetTypeByMetadataName(vectorType.FullName!)!
                .ToMinimalDisplayString(script.Model, position);
        }
        var number = 1;
        while (names.Contains(stem + number))
        {
            number++;
        }
        var member = stem + number;
        var id = Guid.NewGuid().ToString("N");
        var label = $"{stem} {number}";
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
        var range = (port.IsNumericInput || port.IsVectorInput) && port.Minimum is { } min && port.Maximum is { } max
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
                    // Input in the same attribute list may also be renamed. Remove only Range and the adjacent comma to avoid overlapping replacements.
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
                if (port.IsVectorInput && port.ComponentDefault is { } vector)
                {
                    args = ", " + string.Join(", ", Enumerable.Range(0, vector.Count).Select(axis => Number(vector[axis])));
                }
                if (!port.IsOutput && port.Type == "Color")
                {
                    args = $", 0x{(uint)port.DefaultValue:X8}u";
                }
                if (port.Group is { } group)
                {
                    args += $", Group = {Literal(group)}";
                }
                if (port.Order != 0)
                {
                    args += $", Order = {port.Order.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                }
                if (port.Unit is { } unit)
                {
                    args += $", Unit = {Literal(unit)}";
                }
                if (port.ObjectKind != ComponentObjectKind.Any)
                {
                    args += $", ObjectKind = global::NanoVideo.Scripting.ComponentObjectKind.{port.ObjectKind}";
                }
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
