using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ScriptCopy
{
    private static readonly Regex copyScope = new(
        @"\A\s*namespace\s+(Copy[0-9a-f]{32})\s*\{", RegexOptions.NonBacktracking);

    internal static string Scope(ScriptAsset script) => copyScope.Match(script.Source).Groups[1].Value;

    /// <summary>Returns only source files that require updates in the copy, indexed by original script ID. The caller then isolates namespaces.</summary>
    public static IReadOnlyDictionary<Guid, string> RemapResources(ProjectDocument document,
        IReadOnlyDictionary<Guid, Guid> copies) => RemapResources(document, copies, default);

    public static IReadOnlyDictionary<Guid, string> RemapResources(ProjectDocument document,
        IReadOnlyDictionary<Guid, Guid> copies, CancellationToken token)
        => ForIsolation(document, copies, null, token);

    /// <summary>Updates asset IDs and helper type references in a copy during one semantic analysis without running scripts.</summary>
    public static IReadOnlyDictionary<Guid, string> ForIsolation(ProjectDocument document,
        IReadOnlyDictionary<Guid, Guid> copies, string? scope, CancellationToken token, bool independent = true,
        IReadOnlyDictionary<string, string>? paths = null)
    {
        token.ThrowIfCancellationRequested();
        var selected = document.Scripts.Where(s => !s.Missing && s.Kind != "Shader" &&
            copies.TryGetValue(s.Id, out var id) && id != Guid.Empty && id != s.Id).ToArray();
        if (selected.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }
        var remapped = copies.Where(pair => pair.Value != Guid.Empty && pair.Value != pair.Key)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        HashSet<Guid> owners = remapped.Count == selected.Length && paths is null ? [] : selected.Where(s =>
            s.Kind == "Draw" || s.Source.Contains("AssetDatabase", StringComparison.Ordinal) || s.Ports.Any(p => p.IsOutput && p.Type == "Layer") ||
            s.Source.Contains("@resource", StringComparison.Ordinal) || s.Source.Contains("DrawCommand", StringComparison.Ordinal))
            .Select(s => s.Id).ToHashSet();
        var scripts = ScriptBindings.Inputs(document.Scripts, selected);
        if (owners.Count == 0 && (scope is null || !independent || !selected.Any(s => ScriptAsset.IsFullSource(s.Source)) ||
            scripts.Length == selected.Length && !selected.Any(ScriptBindings.HasExternalName)))
        {
            return new Dictionary<Guid, string>();
        }
        return VersionDrawResources.Remap(scripts, owners, remapped, scope, independent, token, paths);
    }

    public static ScriptAsset Isolate(ScriptAsset script, string scope)
    {
        if (script.Kind == "Shader" || !ScriptAsset.IsFullSource(script.Source))
        {
            return script;
        }
        var tree = CSharpSyntaxTree.ParseText(script.Source, new(LanguageVersion.CSharp14));
        var root = tree.GetCompilationUnitRoot();
        var edits = new List<TextChange>();
        var declaration = root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();
        if (declaration is not null)
        {
            edits.Add(new(declaration.SemicolonToken.Span, "\n{"));
        }
        // NanoVideo.ProjectScripts inside Copy… shadows the global NanoVideo.Core and NanoVideo.Scripting namespaces.
        // Qualify only host APIs so copied helpers can still refer to each other through user namespaces.
        foreach (var name in root.DescendantNodes().OfType<QualifiedNameSyntax>())
        {
            if (name.Left is IdentifierNameSyntax { Identifier.ValueText: "NanoVideo" } &&
                name.Right.Identifier.ValueText is "Core" or "Scripting" &&
                !name.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Any(ns => ns.Name.Span.Contains(name.Span)))
            {
                edits.Add(new(new(name.SpanStart, 0), "global::"));
            }
        }
        var source = tree.GetText().WithChanges(edits.OrderBy(edit => edit.Span.Start)).ToString();
        if (declaration is not null)
        {
            source += "\n}";
        }
        return script with
        {
            Source = $"namespace {scope}\n{{\n{source}\n}}",
            TypeName = script.TypeName is { } type ? $"{scope}.{type}" : null
        };
    }
}
