using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Resolve editor-only AXAML within the project asset index. No provider, file or network access.</summary>
public static class EditorViews
{
    private static readonly ConditionalWeakTable<ScriptAsset[], Lazy<Dictionary<Guid, List<(TextSpan Span, string Path)>>>> views = new();

    public static ProjectResource Resolve(IEnumerable<ProjectResource> resources, string owner, string source)
    {
        var path = Relative(owner, source);
        return resources.FirstOrDefault(item => item.Path == path && item.Extension == ".axaml" && !item.Missing)
            ?? throw new InvalidDataException($"{owner} → {source}");
    }

    public static XElement Parse(ProjectResource resource)
    {
        try
        {
            using var input = new StringReader(resource.Source);
            using var xml = XmlReader.Create(input, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XElement.Load(xml, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        }
        catch (XmlException error)
        {
            throw new InvalidDataException($"{resource.Path} ({error.LineNumber},{error.LinePosition}) {error.Message}", error);
        }
    }

    private static string? Relative(string owner, string source)
    {
        if (string.IsNullOrWhiteSpace(source) || source.IndexOfAny([':', '\\', '?', '#']) >= 0 || source.StartsWith('/'))
        {
            return null;
        }
        var parts = owner.Replace('\\', '/').Split('/').SkipLast(1).ToList();
        foreach (var part in source.Split('/'))
        {
            if (part == ".." && parts.Count > 1)
            {
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part is ".." or "")
            {
                return null;
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }
        return parts.FirstOrDefault() == "Assets" ? string.Join('/', parts) : null;
    }

    private static IEnumerable<(TextSpan Span, string Path)> Views(ScriptAsset[] scripts, ScriptAsset script) =>
        MayHaveViews(script)
            ? views.GetValue(scripts, static items => new(() => Inspect(items))).Value.GetValueOrDefault(script.Id) ?? [] : [];

    private static bool MayHaveViews(ScriptAsset script) =>
        !script.Missing && script.Kind != "Shader" && script.Path is not null &&
        (script.Source.Contains("View", StringComparison.Ordinal) || script.Source.Contains("\\u", StringComparison.Ordinal) ||
            script.Source.Contains("\\U", StringComparison.Ordinal));

    private static Dictionary<Guid, List<(TextSpan Span, string Path)>> Inspect(ScriptAsset[] scripts)
    {
        // Resolve const fields, nameof and concatenations across the project without loading or running user code.
        // Cache only locations and paths. A shared constant may have non-editor uses so rewrite the attribute argument itself.
        Dictionary<Guid, List<(TextSpan Span, string Path)>> result = [];
        var inputs = scripts.Where(script => !script.Missing && script.Kind != "Shader").ToArray();
        var (compilation, trees) = VersionDrawResources.Parse(inputs, default);
        for (var i = 0; i < trees.Length; i++)
        {
            if (!MayHaveViews(inputs[i]))
            {
                continue;
            }
            var model = compilation.GetSemanticModel(trees[i]);
            foreach (var argument in trees[i].GetRoot().DescendantNodes().OfType<AttributeArgumentSyntax>())
            {
                if (argument.NameEquals?.Name.Identifier.ValueText != "View" ||
                    argument.Parent?.Parent is not AttributeSyntax attribute ||
                    !IsEditorAttribute(model, attribute) ||
                    model.GetConstantValue(argument.Expression) is not { HasValue: true, Value: string path })
                {
                    continue;
                }
                if (!result.TryGetValue(inputs[i].Id, out var references))
                {
                    result[inputs[i].Id] = references = [];
                }
                references.Add((argument.Expression.Span, path));
            }
        }
        return result;
    }

    private static bool IsEditorAttribute(SemanticModel model, AttributeSyntax attribute)
    {
        // Scripting is intentionally not referenced by the asset index. Exclude unrelated, locally declared attributes.
        if (model.GetTypeInfo(attribute).Type is { TypeKind: not TypeKind.Error })
        {
            return false;
        }
        var alias = attribute.Name is IdentifierNameSyntax identifier ? model.GetAliasInfo(identifier) : null;
        var name = alias?.Target.Name ?? attribute.Name.GetLastToken().ValueText;
        return name is "EditorWindowMenu" or "EditorWindowMenuAttribute" or "CustomEditor" or "CustomEditorAttribute" or
            "PropertyDrawer" or "PropertyDrawerAttribute";
    }

    private static IEnumerable<XAttribute> Includes(XElement root) =>
        root.DescendantsAndSelf().Where(element => element.Name.LocalName is "StyleInclude" or "ResourceInclude" or "Include")
            .Select(element => element.Attribute("Source")).OfType<XAttribute>();

    internal static IEnumerable<Guid> Dependencies(ProjectDocument document, ProjectResource? resource, ScriptAsset? script)
    {
        try
        {
            var references = resource is { Missing: false, Extension: ".axaml" }
                ? Includes(Parse(resource)).Select(attribute => Relative(resource.Path, attribute.Value))
                : script is { Path: { } path }
                    ? Views(document.Scripts, script).Select(view => Relative(path, view.Path)) : [];
            var paths = references.OfType<string>().ToHashSet(StringComparer.Ordinal);
            return document.Resources.Where(item => item.Extension == ".axaml" && paths.Contains(item.Path)).Select(item => item.Id);
        }
        catch (InvalidDataException)
        {
            // A broken template only affects its own editor. Report the location when opening it.
            return [];
        }
    }

    public static ProjectDocument Relocate(ProjectDocument previous, ProjectDocument current,
        IReadOnlyDictionary<Guid, Guid>? copies = null)
    {
        var oldViews = previous.Resources.Where(item => item.Extension == ".axaml")
            .ToDictionary(item => item.Path, item => copies?.GetValueOrDefault(item.Id, item.Id) ?? item.Id);
        if (oldViews.Count == 0)
        {
            return current;
        }
        var owners = copies?.ToDictionary(pair => pair.Value, pair => pair.Key);
        var targets = current.Resources.Where(item => item.Extension == ".axaml").ToDictionary(item => item.Id);
        string? Rewrite(string? oldPath, string? newPath, string source)
        {
            if (oldPath is null || newPath is null || Relative(oldPath, source) is not { } original ||
                !oldViews.TryGetValue(original, out var id) || !targets.TryGetValue(id, out var target) ||
                Relative(newPath, source) == target.Path)
            {
                return null;
            }
            return Path.GetRelativePath(Path.GetDirectoryName(newPath)!, target.Path).Replace('\\', '/');
        }

        var resources = current.Resources.Select(item =>
        {
            if (item.Extension != ".axaml" || item.Missing)
            {
                return item;
            }
            var old = previous.Resources.FirstOrDefault(value => value.Id == (owners?.GetValueOrDefault(item.Id, item.Id) ?? item.Id));
            try
            {
                var root = Parse(item);
                var changed = false;
                foreach (var attribute in Includes(root))
                {
                    if (Rewrite(old?.Path, item.Path, attribute.Value) is { } target)
                    {
                        attribute.Value = target;
                        changed = true;
                    }
                }
                return changed ? item with { Source = root.ToString(SaveOptions.DisableFormatting) } : item;
            }
            catch (InvalidDataException)
            {
                return item;
            }
        }).ToArray();
        var scripts = current.Scripts.Select(item =>
        {
            if (!MayHaveViews(item))
            {
                return item;
            }
            var old = previous.Scripts.FirstOrDefault(value => value.Id == (owners?.GetValueOrDefault(item.Id, item.Id) ?? item.Id));
            var source = item.Source;
            foreach (var (span, path) in Views(current.Scripts, item).Reverse())
            {
                if (Rewrite(old?.Path, item.Path, path) is { } target)
                {
                    source = source[..span.Start] + SyntaxFactory.Literal(target).Text + source[span.End..];
                }
            }
            return source == item.Source ? item : item with { Source = source };
        }).ToArray();
        return current with { Resources = resources, Scripts = scripts };
    }
}
