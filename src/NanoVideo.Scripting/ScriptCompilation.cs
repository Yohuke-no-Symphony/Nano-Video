using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed class ScriptCompilation
{
    private const string HEADER = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Projects;
        using NanoVideo.Scripting;

        public sealed class Node
        {
        """ + "\n";

    private const string METHOD = "public static object Evaluate(FrameContext frame, double energy)\n{\n";
    internal static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(path => Path.GetFileName(path) is "mscorlib.dll" or "netstandard.dll" or "Microsoft.CSharp.dll" ||
            Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
        .Append(typeof(FrameContext).Assembly.Location).Append(typeof(ScriptPort).Assembly.Location)
        .Distinct().Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    private readonly bool complete;
    private readonly SourceText text;
    private readonly ClassDeclarationSyntax node;

    internal ScriptCompilation(string source, CancellationToken token = default)
    {
        text = SourceText.From(source);
        var options = new CSharpParseOptions(LanguageVersion.CSharp14);
        var tree = CSharpSyntaxTree.ParseText(source, options, "Node.cs", System.Text.Encoding.UTF8, cancellationToken: token);
        var full = tree.GetCompilationUnitRoot(token).DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (full is not null && ScriptAsset.IsFullSource(source))
        {
            complete = true;
            node = full;
        }
        else
        {
            tree = CSharpSyntaxTree.ParseText(HEADER + source + "\n}", options, "Node.cs", System.Text.Encoding.UTF8, cancellationToken: token);
            node = tree.GetCompilationUnitRoot(token).Members.OfType<ClassDeclarationSyntax>().First();
            IsMethodBody = !node.Members.Any(member => member is PropertyDeclarationSyntax or MethodDeclarationSyntax
                { Identifier.ValueText: "Evaluate" });
            if (IsMethodBody)
            {
                tree = CSharpSyntaxTree.ParseText(HEADER + METHOD + source + "\n}\n}", options, "Node.cs", System.Text.Encoding.UTF8, cancellationToken: token);
                node = tree.GetCompilationUnitRoot(token).Members.OfType<ClassDeclarationSyntax>().First();
            }
        }
        Compilation = CSharpCompilation.Create("NanoVideo.Node", [tree], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug));
        Model = Compilation.GetSemanticModel(tree);
    }

    internal ScriptCompilation(CSharpCompilation compilation, ClassDeclarationSyntax target)
    {
        complete = true;
        node = target;
        text = target.SyntaxTree.GetText();
        Compilation = compilation;
        Model = compilation.GetSemanticModel(target.SyntaxTree);
    }

    internal ClassDeclarationSyntax Target => node;
    internal int? ClassStart => complete ? node.OpenBraceToken.Span.End : null;
    internal int PrefixLength => complete ? 0 : HEADER.Length + (IsMethodBody ? METHOD.Length : 0);
    internal bool IsMethodBody { get; }
    internal CSharpCompilation Compilation { get; }
    internal SemanticModel Model { get; }
    internal IEnumerable<PropertyDeclarationSyntax> Properties => node.Members.OfType<PropertyDeclarationSyntax>();

    internal ScriptAnalysis Analyze(IEnumerable<Diagnostic> results, CancellationToken token = default)
    {
        var errors = results.Where(item => item.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Select(item =>
            {
                var position = Position(item.Location.SourceSpan.Start);
                return new ScriptDiagnostic(item.Id, item.GetMessage(), position.Line + 1, position.Character + 1,
                    item.Severity == DiagnosticSeverity.Error) { Length = Math.Max(1, item.Location.SourceSpan.Length) };
            })
            .ToList();
        foreach (var item in node.DescendantNodes())
        {
            token.ThrowIfCancellationRequested();
            var unstable = item switch
            {
                MemberAccessExpressionSyntax access => Model.GetSymbolInfo(access, token).Symbol?.ToDisplayString() is
                    "System.DateTime.Now" or "System.DateTime.UtcNow" or "System.DateTime.Today" or
                    "System.DateTimeOffset.Now" or "System.DateTimeOffset.UtcNow" or "System.Random.Shared" or
                    "System.Environment.TickCount" or "System.Environment.TickCount64",
                BaseObjectCreationExpressionSyntax creation when creation.ArgumentList?.Arguments.Count is null or 0 =>
                    Model.GetTypeInfo(creation, token).Type?.ToDisplayString() == "System.Random",
                FieldDeclarationSyntax field => field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                    !field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword),
                _ => false
            };
            if (unstable)
            {
                errors.Add(DiagnosticAt(item.SpanStart, "VM2004", "ScriptUnstableEvaluation", false));
            }
        }
        if (IsMethodBody)
        {
            return new([], errors.ToArray(), true);
        }
        var ports = new List<ScriptPort>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var vectorType = Compilation.GetTypeByMetadataName(typeof(Vector2).FullName!);
        var definition = Model.GetDeclaredSymbol(node, token);
        var hierarchy = new List<INamedTypeSymbol>();
        for (var type = definition; type is not null && type.SpecialType != SpecialType.System_Object; type = type.BaseType)
        {
            hierarchy.Add(type);
        }
        foreach (var symbol in hierarchy.SelectMany(type => type.GetMembers().OfType<IPropertySymbol>()).DistinctBy(p => p.Name))
        {
            token.ThrowIfCancellationRequested();
            var attributes = symbol.GetAttributes();
            var input = Find<InputAttribute>(attributes);
            var output = Find<OutputAttribute>(attributes);
            var range = Find<RangeAttribute>(attributes);
            var declaration = input ?? output;
            if (declaration is null && range is null)
            {
                continue;
            }

            void Error(string messageId)
            {
                var location = symbol.Locations.FirstOrDefault();
                var target = location?.SourceTree == node.SyntaxTree ? location.SourceSpan.Start : node.Identifier.SpanStart;
                errors.Add(DiagnosticAt(target, "VM2001", messageId, true));
            }

            if (declaration is null || input is not null && output is not null)
            {
                Error("ScriptPortDeclaration");
                continue;
            }
            var values = declaration.ConstructorArguments;
            if (values.Length < 2 || values[0].Value is not string id || string.IsNullOrWhiteSpace(id)
                || values[1].Value is not string name || string.IsNullOrWhiteSpace(name) || !identities.Add(id))
            {
                Error("ScriptPortIdentity");
                continue;
            }
            if (symbol.IsStatic || symbol.GetMethod?.DeclaredAccessibility != Accessibility.Public ||
                input is not null && (symbol.SetMethod?.DeclaredAccessibility != Accessibility.Public || symbol.SetMethod.IsInitOnly))
            {
                Error("ScriptPortAccess");
                continue;
            }
            var isLayer = output is not null && symbol.Type is IArrayTypeSymbol { Rank: 1 } array &&
                array.ElementType.ToDisplayString() == typeof(DrawCommand).FullName;
            if (input is not null && symbol.Type is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Single })
            {
                if (range is not null || input.ApplicationSyntaxReference?.GetSyntax(token) is AttributeSyntax
                    { ArgumentList.Arguments.Count: > 2 })
                {
                    Error("ScriptSeriesAttributes");
                    continue;
                }
                ports.Add(new(id, name, "Series", false, symbol.Name));
                continue;
            }
            var isVector = SymbolEqualityComparer.Default.Equals(symbol.Type, vectorType);
            if (symbol.Type.SpecialType != SpecialType.System_Double && !isLayer && !isVector ||
                !isVector && values.Length == 4)
            {
                Error("ScriptPortTypes");
                continue;
            }
            if (isVector)
            {
                var (componentX, componentY) = VectorPorts.Components("Code", id);
                if (!identities.Add(componentX) || !identities.Add(componentY))
                {
                    Error("ScriptPortIdentity");
                    continue;
                }
            }
            var initial = values.Length > 2 && values[2].Value is double number ? number : 0;
            var y = values.Length == 4 && values[3].Value is double second ? second : 0;
            double? minimum = null;
            double? maximum = null;
            if (range is not null)
            {
                if (output is not null || range.ConstructorArguments is not [{ Value: double min }, { Value: double max }]
                    || !double.IsFinite(min) || !double.IsFinite(max) || min > max)
                {
                    Error("ScriptRangeBounds");
                    continue;
                }
                minimum = min;
                maximum = max;
            }
            if (!double.IsFinite(initial) || initial < minimum || initial > maximum ||
                isVector && (!double.IsFinite(y) || y < minimum || y > maximum ||
                    input?.ApplicationSyntaxReference?.GetSyntax(token) is AttributeSyntax { ArgumentList.Arguments.Count: 3 }))
            {
                Error("ScriptInputDefault");
                continue;
            }
            var portType = isLayer ? "Layer" : isVector ? "Vector2" : "Number";
            ports.Add(new(id, name, portType, output is not null, symbol.Name, isVector ? 0 : initial, minimum, maximum)
            {
                VectorDefaultValue = isVector && input is not null ? new(initial, y) : null
            });
        }
        var methods = hierarchy.Select(type => type.GetMembers("Evaluate").OfType<IMethodSymbol>().ToArray())
            .FirstOrDefault(items => items.Length > 0) ?? [];
        ScriptDiagnostic ClassError(string id, string messageId) => complete
            ? DiagnosticAt(node.Identifier.SpanStart, id, messageId, true) with { Length = Math.Max(1, node.Identifier.Span.Length) }
            : DiagnosticAt(PrefixLength, id, messageId, true);
        if (methods is not [{ IsStatic: false, IsGenericMethod: false, IsAsync: false, ReturnsVoid: true,
                DeclaredAccessibility: Accessibility.Public, Parameters: [{ RefKind: RefKind.None } parameter] }]
            || parameter.Type.ToDisplayString() != typeof(FrameContext).FullName)
        {
            errors.Add(ClassError("VM2002", "ScriptEvaluateRequired"));
        }
        if (!ports.Any(port => port.IsOutput))
        {
            errors.Add(ClassError("VM2003", "ScriptOutputRequired"));
        }
        return new(ports.ToArray(), errors.ToArray(), false);
    }

    private static AttributeData? Find<T>(IEnumerable<AttributeData> attributes) where T : Attribute =>
        attributes.FirstOrDefault(item => item.AttributeClass?.ToDisplayString() == typeof(T).FullName);

    private LinePosition Position(int offset) => text.Lines.GetLinePosition(Math.Clamp(offset - PrefixLength, 0, text.Length));

    private ScriptDiagnostic DiagnosticAt(int offset, string id, string messageId, bool isError)
    {
        var position = Position(offset);
        return ScriptDiagnostic.Localized(id, messageId, position.Line + 1, position.Character + 1, isError);
    }
}
