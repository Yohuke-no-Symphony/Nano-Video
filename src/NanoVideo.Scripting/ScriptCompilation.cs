using NanoVideo.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

internal sealed partial class ScriptCompilation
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
    internal static readonly ManagedCompiler Compiler = new(
        ScriptLanguage.ReferenceAssemblies.Select(reference => reference.Location).ToArray());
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
        Compilation = Compiler.Create("NanoVideo.Node", [tree]);
        Model = Compilation.GetSemanticModel(tree);
        if (complete)
        {
            node = tree.GetRoot(token).DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(declaration =>
                Model.GetDeclaredSymbol(declaration, token)?.GetAttributes().Any(IsEntry) == true) ?? node;
        }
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
        var definition = Model.GetDeclaredSymbol(node, token);
        var isComponent = definition is not null && definition.GetAttributes().Any(IsComponentEntry);
        var isEditorTool = definition is not null && Find<EditorToolAttribute>(definition.GetAttributes()) is not null;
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
                FieldDeclarationSyntax field => !isComponent && field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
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
        var hierarchy = new List<INamedTypeSymbol>();
        for (var type = definition; type is not null && type.SpecialType != SpecialType.System_Object; type = type.BaseType)
        {
            hierarchy.Add(type);
        }
        ScriptDiagnostic ClassError(string id, string messageId) => complete
            ? DiagnosticAt(node.Identifier.SpanStart, id, messageId, true) with { Length = Math.Max(1, node.Identifier.Span.Length) }
            : DiagnosticAt(PrefixLength, id, messageId, true);
        var methods = hierarchy.Select(type => type.GetMembers(isEditorTool ? "Plan" : "Evaluate").OfType<IMethodSymbol>().ToArray())
            .FirstOrDefault(items => items.Length > 0) ?? [];
        if (isEditorTool)
        {
            if (methods is not [{ IsStatic: false, IsGenericMethod: false, IsAsync: false, ReturnsByRef: false,
                    ReturnsByRefReadonly: false, DeclaredAccessibility: Accessibility.Public,
                    Parameters: [{ RefKind: RefKind.None } snapshot, { RefKind: RefKind.None } selection] } plan] ||
                !Matches<EditorChangeSet>(plan.ReturnType) || !Matches<EditorSnapshot>(snapshot.Type) ||
                !Matches<EditorSelection>(selection.Type))
            {
                errors.Add(ClassError("VM2021", "ScriptEditorToolPlan"));
            }
            return new([], errors.ToArray(), false) { IsEditorTool = true };
        }
        if (isComponent)
        {
            foreach (var field in hierarchy.SelectMany(type => type.GetMembers().OfType<IFieldSymbol>()))
            {
                if (!field.IsStatic || field.IsConst || field.IsReadOnly &&
                    (field.Type.IsUnmanagedType || field.Type.SpecialType == SpecialType.System_String))
                {
                    continue;
                }
                var location = (field.AssociatedSymbol ?? field).Locations.FirstOrDefault();
                var target = location?.SourceTree == node.SyntaxTree ? location.SourceSpan.Start : node.Identifier.SpanStart;
                errors.Add(DiagnosticAt(target, "VM2012", "ScriptComponentState", true));
            }
        }
        var ports = ReadPorts(hierarchy, isComponent, errors,
            new HashSet<ITypeSymbol>(hierarchy.Take(1), SymbolEqualityComparer.Default), token);
        if (methods is not [{ IsStatic: false, IsGenericMethod: false, IsAsync: false, ReturnsVoid: true,
                DeclaredAccessibility: Accessibility.Public } method] ||
            method.Parameters.Length != (isComponent ? 2 : 1) ||
            method.Parameters.Any(parameter => parameter.RefKind != RefKind.None) ||
            !Matches<FrameContext>(method.Parameters[0].Type) ||
            isComponent && !Matches<ComponentInputs>(method.Parameters[1].Type))
        {
            errors.Add(ClassError("VM2002", isComponent ? "ScriptComponentEvaluate" : "ScriptEvaluateRequired"));
        }
        if (!isComponent && !ports.Any(port => port.IsOutput))
        {
            errors.Add(ClassError("VM2003", "ScriptOutputRequired"));
        }
        var metadata = isComponent ? ReadComponent(hierarchy, errors, ClassError) : null;
        if (metadata is not null)
        {
            metadata = metadata with { Buttons = ReadButtons(hierarchy, errors) };
        }
        return new(ports, errors.ToArray(), false) { Component = metadata };
    }

    private ScriptPort[] ReadPorts(List<INamedTypeSymbol> hierarchy, bool isComponent, List<ScriptDiagnostic> errors,
        HashSet<ITypeSymbol> parents, CancellationToken token)
    {
        var ports = new List<ScriptPort>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var vectorType = Compilation.GetTypeByMetadataName(typeof(Vector2).FullName!);
        var tripleType = Compilation.GetTypeByMetadataName(typeof(Vector3).FullName!);
        var symbols = hierarchy.SelectMany(type => type.GetMembers().OfType<IPropertySymbol>())
            .DistinctBy(p => p.Name).ToDictionary(p => p.Name, StringComparer.Ordinal);
        foreach (var symbol in symbols.Values)
        {
            token.ThrowIfCancellationRequested();
            var attributes = symbol.GetAttributes();
            var input = Find<InputAttribute>(attributes);
            var output = Find<OutputAttribute>(attributes);
            var range = Find<RangeAttribute>(attributes);
            var declaration = input ?? output;
            if (declaration is null && range is null && !attributes.Any(IsInspectorAttribute))
            {
                continue;
            }

            void Error(string messageId)
            {
                var location = symbol.Locations.FirstOrDefault();
                var target = location?.SourceTree == node.SyntaxTree ? location.SourceSpan.Start : node.Identifier.SpanStart;
                errors.Add(DiagnosticAt(target, "VM2001", messageId, true));
            }

            if (declaration is null || output is not null && (input is not null || parents.Count > 1))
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
            if (symbol.IsStatic || symbol.IsIndexer || symbol.GetMethod?.DeclaredAccessibility != Accessibility.Public ||
                input is not null && (symbol.SetMethod?.DeclaredAccessibility != Accessibility.Public || symbol.SetMethod.IsInitOnly))
            {
                Error("ScriptPortAccess");
                continue;
            }
            var options = declaration.NamedArguments.DistinctBy(pair => pair.Key)
                .ToDictionary(pair => pair.Key, pair => pair.Value.Value);
            var group = (options.GetValueOrDefault(nameof(InputAttribute.Group)) as string)?.Trim();
            var unit = (options.GetValueOrDefault(nameof(InputAttribute.Unit)) as string)?.Trim();
            var order = options.GetValueOrDefault(nameof(InputAttribute.Order)) is int index ? index : 0;
            var objectKind = options.GetValueOrDefault(nameof(InputAttribute.ObjectKind)) is int kind
                ? (ComponentObjectKind)kind : ComponentObjectKind.Any;
            var argumentCount = input?.ApplicationSyntaxReference?.GetSyntax(token) is AttributeSyntax syntax
                ? syntax.ArgumentList?.Arguments.Count(argument => argument.NameEquals is null) : null;
            var isLayer = !isComponent && output is not null && symbol.Type is IArrayTypeSymbol { Rank: 1 } array &&
                array.ElementType.ToDisplayString() == typeof(DrawCommand).FullName;
            var isObject = isComponent && (symbol.Type.ToDisplayString() == typeof(Guid).FullName || IsAssetReference(symbol.Type));
            var isTime = Matches<VideoTime>(symbol.Type);
            var isTriple = SymbolEqualityComparer.Default.Equals(symbol.Type, tripleType);
            var isVector = isTriple || SymbolEqualityComparer.Default.Equals(symbol.Type, vectorType);
            if (options.ContainsKey(nameof(InputAttribute.ObjectKind)) && (!isObject || !Enum.IsDefined(objectKind)) ||
                readingAsset && objectKind is ComponentObjectKind.Track or ComponentObjectKind.Clip or
                    ComponentObjectKind.TextTrack or ComponentObjectKind.TextClip or ComponentObjectKind.TextTiming ||
                options.ContainsKey(nameof(InputAttribute.Thumbnail)) && !isObject ||
                options.ContainsKey(nameof(InputAttribute.Unit)) &&
                (string.IsNullOrWhiteSpace(unit) || !isVector && !isTime && !IsAssetNumber(symbol.Type) &&
                    symbol.Type.SpecialType != SpecialType.System_Double) ||
                options.ContainsKey(nameof(InputAttribute.Group)) && string.IsNullOrWhiteSpace(group))
            {
                Error("ScriptInspectorMetadata");
                continue;
            }
            if (input is not null && (isObject ||
                !readingAsset && symbol.Type is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Single }))
            {
                if (range is not null || argumentCount > 2)
                {
                    Error(isObject ? "ScriptInputDefault" : "ScriptSeriesAttributes");
                    continue;
                }
                ports.Add(new(id, name, isObject ? "Object" : "Series", false, symbol.Name)
                {
                    Group = group, Order = order, ObjectKind = objectKind,
                    Thumbnail = options.GetValueOrDefault(nameof(InputAttribute.Thumbnail)) is not false
                });
                continue;
            }
            if (isComponent && input is not null && !isVector && !isTime && !IsAssetNumber(symbol.Type) &&
                symbol.Type.SpecialType is not (SpecialType.System_Double or SpecialType.System_UInt32))
            {
                var custom = ReadField(symbol.Type, id, name, symbol.Name, parents, errors, token);
                if (custom is null || range is not null)
                {
                    Error("ScriptComponentPorts");
                    continue;
                }
                if (argumentCount > 2)
                {
                    if (values.Length != 3 || Literal(symbol.Type, values[2]) is not { } value)
                    {
                        Error("ScriptInputDefault");
                        continue;
                    }
                    custom = custom with { LiteralDefault = value.Value };
                }
                ports.Add(custom with { Order = order, Group = group });
                continue;
            }
            var isColor = isComponent && symbol.Type.SpecialType == SpecialType.System_UInt32;
            if (symbol.Type.SpecialType != SpecialType.System_Double && !IsAssetNumber(symbol.Type) &&
                !isTime && !isLayer && !isVector && !isColor ||
                !isVector && values.Length > 3 || argumentCount > 2 && isVector && argumentCount != (isTriple ? 5 : 4))
            {
                Error(isComponent ? "ScriptComponentPorts" : "ScriptPortTypes");
                continue;
            }
            if (isVector && !isComponent)
            {
                var (componentX, componentY) = VectorPorts.Components("Code", id);
                if (!identities.Add(componentX) || !identities.Add(componentY) || isTriple && !identities.Add(id + ".Z"))
                {
                    Error("ScriptPortIdentity");
                    continue;
                }
            }
            var initial = values.Length > 2 && values[2].Value is double number ? number : 0;
            var y = values.Length >= 4 && values[3].Value is double second ? second : 0;
            var z = values.Length == 5 && values[4].Value is double third ? third : 0;
            double? minimum = null;
            double? maximum = null;
            if (range is not null)
            {
                if (output is not null || isColor ||
                    range.ConstructorArguments is not [{ Value: double min }, { Value: double max }]
                    || !double.IsFinite(min) || !double.IsFinite(max) || min > max)
                {
                    Error("ScriptRangeBounds");
                    continue;
                }
                minimum = min;
                maximum = max;
            }
            if (!double.IsFinite(initial) || initial < minimum || initial > maximum ||
                isColor && (initial < 0 || initial > uint.MaxValue || !double.IsInteger(initial)) ||
                readingAsset && symbol.Type.SpecialType == SpecialType.System_Int32 &&
                    (initial is < int.MinValue or > int.MaxValue || !double.IsInteger(initial)) ||
                readingAsset && symbol.Type.SpecialType == SpecialType.System_Single && !float.IsFinite((float)initial) ||
                isVector && (!double.IsFinite(y) || y < minimum || y > maximum || argumentCount == 3) ||
                isTriple && (!double.IsFinite(z) || z < minimum || z > maximum) ||
                values.Length > 2 && values[2].Value is not double)
            {
                Error("ScriptInputDefault");
                continue;
            }
            var portType = isLayer ? "Layer" : isTriple ? "Vector3" : isVector ? "Vector2" : isColor ? "Color" : "Number";
            ports.Add(new(id, name, portType, output is not null, symbol.Name, isVector ? 0 : initial, minimum, maximum)
            {
                Group = group, Unit = unit, Order = order,
                ValueType = isTime ? typeof(VideoTime).FullName : null,
                Widget = isTime ? "time" : null,
                VectorDefaultValue = isVector && !isTriple && input is not null ? new(initial, y) : null,
                ExtendedDefaultValue = isTriple && input is not null ? new(initial, y, z) : null
            });
        }
        if (isComponent)
        {
            Decorate(ports, symbols, errors);
        }
        return [.. ports];
    }

    private static ComponentMetadata ReadComponent(List<INamedTypeSymbol> hierarchy, List<ScriptDiagnostic> errors,
        Func<string, string, ScriptDiagnostic> classError)
    {
        var stateful = hierarchy[0].AllInterfaces.Any(Matches<IStatefulComponent>);
        var attributes = hierarchy.SelectMany(type => type.GetAttributes()).ToArray();
        var fixedRate = stateful ? new FrameRate(60) : null;
        if (Find<SimulationRateAttribute>(attributes) is { } rate)
        {
            if (stateful && rate.ConstructorArguments is [{ Value: int numerator }, { Value: int denominator }] &&
                numerator > 0 && denominator > 0)
            {
                fixedRate = new(numerator, denominator);
            }
            else
            {
                errors.Add(classError("VM2014", "ScriptSimulationRate"));
            }
        }
        var dependencies = new List<string>();
        foreach (var marker in attributes.Where(item => Matches<RequireComponentAttribute>(item.AttributeClass)))
        {
            foreach (var argument in marker.ConstructorArguments)
            {
                if (argument.Kind == TypedConstantKind.Array)
                {
                    if (argument.IsNull)
                    {
                        errors.Add(classError("VM2015", "ScriptRequiredType"));
                        continue;
                    }
                    foreach (var item in argument.Values)
                    {
                        Add(item);
                    }
                }
                else
                {
                    Add(argument);
                }
            }
        }
        var group = hierarchy.LastOrDefault(type => Find<DisallowMultipleComponentAttribute>(type.GetAttributes()) is not null);
        return new(hierarchy.Skip(1).Select(type => type.ToDisplayString()).ToArray(),
            group?.ToDisplayString(), dependencies.Distinct(StringComparer.Ordinal).ToArray(), fixedRate);

        void Add(TypedConstant argument)
        {
            var name = argument.Value switch
            {
                INamedTypeSymbol { TypeKind: TypeKind.Class } type => type.ToDisplayString(),
                string id => id.Trim(),
                _ => null
            };
            if (string.IsNullOrWhiteSpace(name) || name == hierarchy[0].ToDisplayString())
            {
                errors.Add(classError("VM2015", "ScriptRequiredType"));
                return;
            }
            dependencies.Add(name);
        }
    }

    internal static bool IsComponentEntry(AttributeData marker) =>
        Matches<ComponentMenuAttribute>(marker.AttributeClass) || Matches<AddComponentMenuAttribute>(marker.AttributeClass);

    internal static bool IsEntry(AttributeData marker) =>
        Matches<NodeMenuAttribute>(marker.AttributeClass) || IsComponentEntry(marker) ||
        Matches<EditorToolAttribute>(marker.AttributeClass);

    // Roslyn resolves aliases and Attribute suffixes. Check the assembly too so project types with matching names cannot be mistaken for host contracts.
    internal static bool Matches<T>(ITypeSymbol? symbol) => symbol is not null &&
        symbol.ToDisplayString() == typeof(T).FullName &&
        symbol.ContainingAssembly?.Identity.Name == typeof(T).Assembly.GetName().Name;

    private static AttributeData? Find<T>(IEnumerable<AttributeData> attributes) where T : Attribute =>
        attributes.FirstOrDefault(item => Matches<T>(item.AttributeClass));

    private LinePosition Position(int offset) => text.Lines.GetLinePosition(Math.Clamp(offset - PrefixLength, 0, text.Length));

    private ScriptDiagnostic DiagnosticAt(int offset, string id, string messageId, bool isError)
    {
        var position = Position(offset);
        return ScriptDiagnostic.Localized(id, messageId, position.Line + 1, position.Character + 1, isError);
    }
}
