using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// Reference editing and freezing share syntax and symbol rules. Neither emits assemblies, loads user types or runs scripts.
internal sealed class VersionDrawResources(CSharpCompilation compilation, CancellationToken token,
    ScriptResourceChanges? changes = null)
{
    private static readonly MetadataReference[] references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(path => Path.GetFileName(path) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
            "System.Collections.dll" or "System.Linq.dll" or "netstandard.dll")
        .Append(typeof(FrameContext).Assembly.Location).Append(typeof(ComponentCatalog).Assembly.Location).Distinct()
        .Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private readonly Dictionary<SyntaxTree, SemanticModel> models = [];
    private readonly ScriptAssetUsage usage = new();
    private readonly Dictionary<ISymbol, List<ExpressionSyntax>> values = new(SymbolEqualityComparer.Default);
    private readonly Stack<SyntaxNode> members = [];
    private readonly Stack<ExpressionSyntax> inputs = [];
    private readonly Stack<ExpressionSyntax> optionalInputs = [];

    internal static ScriptAssetUsage Collect(ProjectDocument document, VisualNode[] draw, HashSet<Guid> components,
        CancellationToken token, HashSet<Guid> runtimeScripts)
    {
        var active = draw.DistinctBy(node => node.ScriptId ?? node.Id).ToArray();
        var ids = active.Select(node => node.ScriptId ?? node.Id).ToHashSet();
        ids.UnionWith(components);
        var scripts = document.Scripts.Where(s => runtimeScripts.Contains(s.Id) && !s.Missing)
            .Concat(active.Where(n => n.ScriptId is null).Select(n => new ScriptAsset(n.Id, n.Kind, n.Label, n.Source, n.Ports)))
            .DistinctBy(s => s.Id).ToArray();
        var (compilation, trees) = Parse(scripts, token);
        var analysis = new VersionDrawResources(compilation, token);
        for (var i = 0; i < trees.Length; i++)
        {
            if (ids.Contains(scripts[i].Id))
            {
                analysis.ReadRoot(trees[i].GetRoot(token), strict: true);
            }
        }
        analysis.FindInputs();
        analysis.FollowValues();
        return analysis.usage;
    }

    internal static Dictionary<Guid, ScriptAssetUsage> Inspect(ScriptAsset[] scripts, HashSet<Guid> owners)
        => Inspect(scripts, owners, null, default);

    internal static IReadOnlyDictionary<Guid, string> Remap(ScriptAsset[] scripts, HashSet<Guid> owners,
        IReadOnlyDictionary<Guid, Guid> copies, string? scope, bool independent, CancellationToken token,
        IReadOnlyDictionary<string, string>? paths = null)
    {
        var changes = new ScriptResourceChanges(copies, scope, independent, paths);
        Inspect(scripts, owners, changes, token);
        return changes.Apply();
    }

    private static Dictionary<Guid, ScriptAssetUsage> Inspect(ScriptAsset[] scripts, HashSet<Guid> owners,
        ScriptResourceChanges? changes, CancellationToken token)
    {
        var (compilation, trees) = Parse(scripts, token);
        changes?.Bind(scripts, trees);
        var result = new Dictionary<Guid, ScriptAssetUsage>();
        for (var i = 0; i < trees.Length; i++)
        {
            if (!owners.Contains(scripts[i].Id))
            {
                continue;
            }
            // Share the compilation but track calls per script to distinguish assets passed through the same helper.
            var analysis = new VersionDrawResources(compilation, token, changes);
            analysis.ReadRoot(trees[i].GetRoot(token), strict: false);
            analysis.FindInputs();
            analysis.FollowValues();
            if (changes is null && (analysis.usage.Ids.Count > 0 || analysis.usage.UsesDirectory))
            {
                result[scripts[i].Id] = analysis.usage;
            }
        }
        changes?.Qualify(scripts, trees, compilation, token);
        return result;
    }

    internal static (CSharpCompilation Compilation, SyntaxTree[] Trees) Parse(ScriptAsset[] scripts, CancellationToken token)
    {
        var sources = ScriptClassSource.UpgradeForProject(scripts);
        var trees = scripts.Select((s, i) => CSharpSyntaxTree.ParseText(sources[i], new(LanguageVersion.CSharp14),
            s.Path ?? s.Label, cancellationToken: token)).ToArray();
        var compilation = CSharpCompilation.Create("NanoVideo.DrawReferences", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return (compilation, trees);
    }

    private void ReadRoot(SyntaxNode root, bool strict)
    {
        foreach (var entry in root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.ValueText is "Evaluate" or "Prepare" or "Initialize" or "Advance"))
        {
            members.Push(entry);
        }
        var source = root.SyntaxTree.GetText(token);
        foreach (var trivia in root.DescendantTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)))
        {
            var text = trivia.ToString().AsSpan(2).Trim();
            const string FOLDER = "@resource-folder";
            if (text.StartsWith(FOLDER, StringComparison.Ordinal) &&
                (text.Length == FOLDER.Length || char.IsWhiteSpace(text[FOLDER.Length])) &&
                string.IsNullOrWhiteSpace(source.ToString(TextSpan.FromBounds(source.Lines.GetLineFromPosition(trivia.SpanStart).Start, trivia.SpanStart))))
            {
                var path = text[FOLDER.Length..].Trim().ToString().TrimEnd('/');
                if (path.Length == 0 || path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    if (strict)
                    {
                        throw VersionScope.Missing(text.ToString());
                    }
                    continue;
                }
                usage.UsesDirectory = true;
                usage.Searches.Add(("", [path], true, null));
                var offset = trivia.ToString().LastIndexOf(path, StringComparison.Ordinal);
                changes?.RecordFolder(root.SyntaxTree, new(trivia.SpanStart + offset, path.Length), path, false);
                continue;
            }
            const string PREFIX = "@resource";
            if (!text.StartsWith(PREFIX, StringComparison.Ordinal) ||
                text.Length > PREFIX.Length && !char.IsWhiteSpace(text[PREFIX.Length]))
            {
                continue;
            }
            var line = source.Lines.GetLineFromPosition(trivia.SpanStart);
            if (!string.IsNullOrWhiteSpace(source.ToString(line.Span)[..(trivia.SpanStart - line.Start)]))
            {
                continue;
            }
            if (!Guid.TryParse(text[PREFIX.Length..].Trim(), out var id) || id == Guid.Empty)
            {
                if (strict)
                {
                    throw VersionScope.Missing($"{root.SyntaxTree.FilePath} ({line.LineNumber + 1}) {text}");
                }
                continue;
            }
            usage.Ids.Add(id);
            changes?.Record(root.SyntaxTree, trivia.SpanStart, trivia.ToString(), text[PREFIX.Length..].Trim(), id);
        }
    }

    private SemanticModel Model(SyntaxNode node)
    {
        if (!models.TryGetValue(node.SyntaxTree, out var model))
        {
            models.Add(node.SyntaxTree, model = compilation.GetSemanticModel(node.SyntaxTree));
        }
        return model;
    }

    private void Link(ISymbol symbol, ExpressionSyntax expression)
    {
        if (!values.TryGetValue(symbol, out var list))
        {
            values.Add(symbol, list = []);
        }
        list.Add(expression);
    }

    private void FindInputs()
    {
        var visited = new HashSet<SyntaxNode>();
        while (members.TryPop(out var member))
        {
            token.ThrowIfCancellationRequested();
            if (!visited.Add(member))
            {
                continue;
            }
            var model = Model(member);
            foreach (var node in member.DescendantNodesAndSelf(n => n == member || n is not LocalFunctionStatementSyntax))
            {
                if (node is AssignmentExpressionSyntax assignment &&
                    model.GetSymbolInfo(assignment.Left, token).Symbol is { } target)
                {
                    if (target.Name == nameof(DrawCommand.TextStyleId) && target.ContainingType?.ToDisplayString() == typeof(DrawCommand).FullName)
                    {
                        inputs.Push(assignment.Right);
                    }
                    else
                    {
                        Link(target, assignment.Right);
                    }
                }
                if (node is IdentifierNameSyntax identifier && model.GetSymbolInfo(identifier, token).Symbol is { } symbol &&
                    symbol is IFieldSymbol or IPropertySymbol)
                {
                    if (symbol is IPropertySymbol property && property.Type.ToDisplayString() == typeof(AssetReader).FullName)
                    {
                        usage.UsesDirectory = true;
                    }
                    foreach (var declaration in symbol.DeclaringSyntaxReferences)
                    {
                        members.Push(declaration.GetSyntax(token));
                    }
                }
                if (node is not (InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax) ||
                    model.GetSymbolInfo(node, token).Symbol is not IMethodSymbol method)
                {
                    continue;
                }
                var owner = method.ContainingType?.ToDisplayString();
                var input = owner == typeof(FrameMaterials).FullName && method.Name == nameof(FrameMaterials.CreateInstance) ? 0 :
                    owner == typeof(MaterialInstance).FullName && method.MethodKind == MethodKind.Constructor ? 0 :
                    owner == typeof(MaterialInstance).FullName && method.Name == nameof(MaterialInstance.SetTexture) ? 1 : -1;
                var optional = false;
                if (owner == typeof(AssetReader).FullName && node is InvocationExpressionSyntax invocation)
                {
                    usage.UsesDirectory = true;
                    if (method.Name is "LoadAsset" or "LoadAssetAtPath" or "TryLoadAsset" or "ReadAllText" or
                        "ReadAllBytes" or "ReadBytes" or "OpenRead" or "ReadJson" or "ReadAllLines" or
                        "GetAssetDependencyHash" or "GetMediaInfo" or "GetFileSize" or "Read")
                    {
                        optional = method.Name is "TryLoadAsset" or "LoadAsset" or "LoadAssetAtPath";
                        input = 0;
                    }
                    else if (changes is not null && method.Name == "FindAssets")
                    {
                        CaptureSearch(model, invocation, method);
                    }
                    else if (changes is not null && method.Parameters.Length > 0)
                    {
                        input = 0;
                    }
                }
                if (method.ContainingType?.OriginalDefinition.ToDisplayString() == "NanoVideo.Core.Assets.AssetRef<T>" &&
                    method.Name == "Load" && node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access })
                {
                    usage.UsesDirectory = true;
                    optionalInputs.Push(access.Expression);
                }
                foreach (var declaration in method.DeclaringSyntaxReferences)
                {
                    members.Push(declaration.GetSyntax(token));
                }
                if (input < 0 && method.DeclaringSyntaxReferences.IsEmpty)
                {
                    continue;
                }
                var arguments = node is InvocationExpressionSyntax call ? call.ArgumentList : ((BaseObjectCreationExpressionSyntax)node).ArgumentList;
                foreach (var argument in arguments?.Arguments ?? [])
                {
                    if (model.GetOperation(argument, token) is not IArgumentOperation { Parameter: { } parameter })
                    {
                        continue;
                    }
                    if (parameter.Ordinal == input)
                    {
                        (optional ? optionalInputs : inputs).Push(argument.Expression);
                    }
                    else
                    {
                        Link(parameter.OriginalDefinition, argument.Expression);
                    }
                }
            }
        }
    }

    private void CaptureSearch(SemanticModel model, InvocationExpressionSyntax call, IMethodSymbol method)
    {
        var filter = "";
        var folders = new List<string>();
        foreach (var argument in call.ArgumentList.Arguments)
        {
            if (model.GetOperation(argument, token) is not IArgumentOperation { Parameter: { } parameter })
            {
                return;
            }
            if (parameter.Ordinal == 0)
            {
                if (model.GetConstantValue(argument.Expression, token).Value is not string query)
                {
                    return;
                }
                filter = query;
            }
            else
            {
                foreach (var literal in argument.Expression.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>())
                {
                    if (literal.Token.Value is string folder)
                    {
                        changes?.RecordFolder(literal.SyntaxTree, literal.Span, folder, true);
                        folders.Add(folder);
                    }
                }
                if (folders.Count == 0)
                {
                    return;
                }
            }
        }
        var type = method.TypeArguments.FirstOrDefault()?.ToDisplayString();
        usage.Searches.Add((filter, [.. folders], false, type is null ? null : typeof(AssetReader).Assembly.GetType(type)));
    }

    // Trace assignments, local constants and helpers back from known resource APIs. Ignore ordinary GUID strings and comments.
    private void FollowValues()
    {
        FollowValues(inputs, false);
        FollowValues(optionalInputs, true);
    }

    private void FollowValues(Stack<ExpressionSyntax> inputs, bool optional)
    {
        var visited = new HashSet<ExpressionSyntax>();
        var returnedParameters = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        while (inputs.TryPop(out var expression))
        {
            token.ThrowIfCancellationRequested();
            if (!visited.Add(expression))
            {
                continue;
            }
            var model = Model(expression);
            if (expression is ElementAccessExpressionSyntax element)
            {
                inputs.Push(element.Expression);
                continue;
            }
            if (model.GetConstantValue(expression, token) is { HasValue: true, Value: string value })
            {
                if (Guid.TryParse(value, out var id) && id != Guid.Empty)
                {
                    (optional ? usage.OptionalIds : usage.Ids).Add(id);
                    if (expression is LiteralExpressionSyntax literal)
                    {
                        changes?.Record(literal.SyntaxTree, literal.SpanStart, literal.Token.Text, value.AsSpan().Trim(), id);
                    }
                }
                else if (value.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    (optional ? usage.OptionalPaths : usage.Paths).Add(value);
                    if (expression is LiteralExpressionSyntax path)
                    {
                        changes?.RecordPath(path.SyntaxTree, path.Span, value);
                    }
                }
                // A const gets its value from its declaration. Rewrite only copied declarations and preserve identifiers at use sites.
                if (changes is null || expression is not (IdentifierNameSyntax or MemberAccessExpressionSyntax
                    or ParenthesizedExpressionSyntax or CastExpressionSyntax))
                {
                    continue;
                }
            }
            if (expression is ConditionalExpressionSyntax choice)
            {
                inputs.Push(choice.WhenTrue);
                inputs.Push(choice.WhenFalse);
                continue;
            }
            if (expression is ParenthesizedExpressionSyntax group)
            {
                inputs.Push(group.Expression);
                continue;
            }
            if (expression is CastExpressionSyntax cast)
            {
                inputs.Push(cast.Expression);
                continue;
            }
            if (expression is SwitchExpressionSyntax selection)
            {
                foreach (var arm in selection.Arms)
                {
                    inputs.Push(arm.Expression);
                }
                continue;
            }
            if (model.GetSymbolInfo(expression, token).Symbol is not { } symbol)
            {
                continue;
            }
            if (symbol is IMethodSymbol invoked && expression is InvocationExpressionSyntax invocation)
            {
                if (invoked.ContainingType?.ToDisplayString() == typeof(AssetReader).FullName)
                {
                    if (invoked.Name == "FindAssets")
                    {
                        CaptureSearch(model, invocation, invoked);
                    }
                    else if (invocation.ArgumentList.Arguments.FirstOrDefault() is { } argument)
                    {
                        inputs.Push(argument.Expression);
                    }
                    continue;
                }
                if (invoked.ContainingType?.ToDisplayString() == typeof(Enumerable).FullName &&
                    invocation.Expression is MemberAccessExpressionSyntax access)
                {
                    inputs.Push(access.Expression);
                    continue;
                }
            }
            if (symbol is IMethodSymbol constructor && constructor.MethodKind == MethodKind.Constructor &&
                (constructor.ContainingType.ToDisplayString() == typeof(AssetReadRequest).FullName ||
                 constructor.ContainingType.OriginalDefinition.ToDisplayString() == "NanoVideo.Core.Assets.AssetRef<T>") &&
                expression is BaseObjectCreationExpressionSyntax creation && creation.ArgumentList?.Arguments.FirstOrDefault() is { } key)
            {
                inputs.Push(key.Expression);
                continue;
            }
            if (symbol is IMethodSymbol method && method.ContainingType?.ToDisplayString() == typeof(Guid).FullName &&
                (method.Name is nameof(Guid.Parse) or nameof(Guid.ParseExact) || method.MethodKind == MethodKind.Constructor))
            {
                if (expression.ChildNodes().OfType<ArgumentListSyntax>().FirstOrDefault()?.Arguments.FirstOrDefault() is { } arg)
                {
                    inputs.Push(arg.Expression);
                }
                continue;
            }
            // The same helper may read ordinary identifiers. Track only calls that feed resource properties.
            if (symbol is IMethodSymbol call && returnedParameters.Count > 0)
            {
                foreach (var parameter in call.OriginalDefinition.Parameters.Where(returnedParameters.Contains))
                {
                    foreach (var argument in values[parameter].Where(value => Caller(value) == expression))
                    {
                        inputs.Push(argument);
                    }
                }
            }
            if (values.TryGetValue(symbol.OriginalDefinition, out var assigned))
            {
                var byCall = symbol is IParameterSymbol &&
                    assigned.Any(value => Caller(value) is { } caller && visited.Contains(caller));
                if (byCall)
                {
                    returnedParameters.Add(symbol.OriginalDefinition);
                }
                foreach (var source in assigned)
                {
                    if (!byCall || Caller(source) is not { } owner || visited.Contains(owner))
                    {
                        inputs.Push(source);
                    }
                }
            }
            foreach (var reference in symbol.DeclaringSyntaxReferences)
            {
                var declaration = reference.GetSyntax(token);
                if (declaration is ForEachStatementSyntax loop)
                {
                    inputs.Push(loop.Expression);
                }
                else if (declaration is VariableDeclaratorSyntax { Initializer.Value: { } initial })
                {
                    inputs.Push(initial);
                }
                else if (declaration is PropertyDeclarationSyntax { Initializer.Value: { } property })
                {
                    inputs.Push(property);
                }
                else if (declaration is BaseMethodDeclarationSyntax or PropertyDeclarationSyntax or LocalFunctionStatementSyntax)
                {
                    foreach (var part in declaration.DescendantNodes(n => n == declaration ||
                        n is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)))
                    {
                        if (part is ReturnStatementSyntax { Expression: { } result })
                        {
                            inputs.Push(result);
                        }
                        else if (part is ArrowExpressionClauseSyntax arrow)
                        {
                            inputs.Push(arrow.Expression);
                        }
                    }
                }
            }
        }
    }

    private static ExpressionSyntax? Caller(ExpressionSyntax expression) =>
        expression.Parent is ArgumentSyntax { Parent.Parent: ExpressionSyntax call } ? call : null;
}
