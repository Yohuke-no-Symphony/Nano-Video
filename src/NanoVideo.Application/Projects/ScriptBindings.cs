using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class ScriptBindings
{
    internal static bool HasExternalName(ScriptAsset script)
    {
        var source = script.Source.AsSpan();
        int start;
        while ((start = source.IndexOf("global::", StringComparison.Ordinal)) >= 0)
        {
            source = source[(start + "global::".Length)..];
            if (!source.StartsWith("NanoVideo.Core.") && !source.StartsWith("NanoVideo.Core;") &&
                !source.StartsWith("NanoVideo.Scripting.") && !source.StartsWith("NanoVideo.Scripting;"))
            {
                return true;
            }
        }
        return false;
    }

    // Explicit global names can reference helpers in another copy or the original project. Add only candidates needed for resolution.
    internal static ScriptAsset[] Inputs(ScriptAsset[] scripts, ScriptAsset[] roots, HashSet<Guid>? assigned = null)
    {
        var ids = roots.Select(s => s.Id).ToHashSet();
        var scopes = roots.Select(ScriptCopy.Scope).ToHashSet();
        // Editor code may depend on runtime helpers. A runtime copy must never promote a project tool to runtime code.
        var includeEditors = roots.Any(s => s.IsEditorOnly);
        var available = scripts.Where(s => ids.Contains(s.Id) || s.Kind != "Shader" && !s.IsNode &&
            (includeEditors || !s.IsEditorOnly) &&
            (assigned is null ? !s.Missing : !assigned.Contains(s.Id)) && !ScriptClassSource.IsGenerated(s.Source)).ToArray();
        var local = available.Where(s => scopes.Contains(ScriptCopy.Scope(s))).ToArray();
        return local.Length != available.Length && local.Any(HasExternalName) ? available : local;
    }

    internal static IEnumerable<Guid> Reachable(ScriptAsset[] scripts, ScriptAsset[] roots, HashSet<Guid> assigned,
        bool explicitOnly = false, CancellationToken token = default)
    {
        if (roots.Length == 0)
        {
            return [];
        }
        var inputs = Inputs(scripts, roots, assigned);
        var scopes = roots.Select(ScriptCopy.Scope).ToHashSet();
        var local = (explicitOnly ? roots : inputs.Where(s => scopes.Contains(ScriptCopy.Scope(s))))
            .Select(s => s.Id).ToHashSet();
        if (inputs.Length == local.Count)
        {
            return local;
        }
        // Across scopes, package only referenced types and their dependencies to avoid including unrelated sibling files.
        var (compilation, trees) = VersionDrawResources.Parse(inputs, token);
        var ids = trees.Select((tree, i) => (tree, inputs[i].Id)).ToDictionary();
        var pending = new Queue<SyntaxTree>(trees.Where(t => local.Contains(ids[t])));
        while (pending.TryDequeue(out var tree))
        {
            token.ThrowIfCancellationRequested();
            var model = compilation.GetSemanticModel(tree);
            foreach (var name in tree.GetRoot(token).DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (model.GetSymbolInfo(name, token).Symbol is not { } symbol || symbol is INamespaceSymbol)
                {
                    continue;
                }
                foreach (var reference in symbol.DeclaringSyntaxReferences)
                {
                    if (local.Add(ids[reference.SyntaxTree]))
                    {
                        pending.Enqueue(reference.SyntaxTree);
                    }
                }
            }
        }
        return local;
    }

    internal static void Qualify(ScriptAsset[] scripts, SyntaxTree[] trees, CSharpCompilation compilation,
        ScriptResourceChanges changes, string scope, bool independent, CancellationToken token)
    {
        var isolated = changes.ModifiedScopes();
        var helpers = trees.Select((tree, i) => (tree, script: scripts[i])).Where(pair => pair.script.Kind == "Code" &&
            !pair.script.IsNode && !ScriptClassSource.IsGenerated(pair.script.Source))
            .ToDictionary(pair => pair.tree, pair => ScriptCopy.Scope(pair.script));
        if (helpers.Count == 0)
        {
            return;
        }
        for (var i = 0; i < trees.Length; i++)
        {
            var tree = trees[i];
            if (!changes.Selected(tree) || !ScriptAsset.IsFullSource(scripts[i].Source))
            {
                continue;
            }
            var model = compilation.GetSemanticModel(tree);
            foreach (var name in tree.GetRoot(token).DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (model.GetSymbolInfo(name, token).Symbol is not INamedTypeSymbol { ContainingType: null } type ||
                    type.IsFileLocal || type.TypeKind == TypeKind.Error || type.Name != name.Identifier.ValueText ||
                    type.ContainingNamespace is not { IsGlobalNamespace: false } ns || type.DeclaringSyntaxReferences.IsEmpty ||
                    type.DeclaringSyntaxReferences.Any(r => !helpers.ContainsKey(r.SyntaxTree)))
                {
                    continue;
                }
                var qualified = name.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax ||
                    name.Parent is MemberAccessExpressionSyntax access && access.Name == name;
                if (qualified)
                {
                    // When duplicating again, redirect explicit references if the shared class now has its own copy.
                    var first = name.Parent!.GetFirstToken();
                    if (first.IsKind(SyntaxKind.GlobalKeyword) && first.Parent is IdentifierNameSyntax
                        { Parent: AliasQualifiedNameSyntax alias } && type.DeclaringSyntaxReferences.All(r =>
                            changes.Selected(r.SyntaxTree) && (independent || isolated.Contains(helpers[r.SyntaxTree]))))
                    {
                        changes.Prefix(tree, alias.ColonColonToken.Span.End, scope + ".");
                    }
                    continue;
                }
                // Leave aliases, locals, partially copied partial classes and unresolved user code intact.
                if (independent && type.DeclaringSyntaxReferences.All(r => !changes.Selected(r.SyntaxTree)) &&
                    !(name is IdentifierNameSyntax id && model.GetAliasInfo(id, token) is not null) &&
                    SymbolEqualityComparer.Default.Equals(ns, model.GetEnclosingSymbol(name.SpanStart, token)?.ContainingNamespace))
                {
                    changes.Prefix(tree, name.SpanStart, ns.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ".");
                }
            }
        }
    }
}
