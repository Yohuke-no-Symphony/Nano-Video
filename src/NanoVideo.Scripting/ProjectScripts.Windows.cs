using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

public sealed partial class ProjectScripts
{
    private readonly Dictionary<string, EditorWindowSchema> windows = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, EditorWindowSchema> Windows => windows;

    private void RegisterWindow(ScriptAsset asset, SyntaxTree tree, ClassDeclarationSyntax declaration,
        INamedTypeSymbol symbol, AttributeData attribute)
    {
        if (attribute.ApplicationSyntaxReference is not { } location ||
            location.SyntaxTree != tree || !declaration.Span.Contains(location.Span))
        {
            return;
        }
        var type = symbol.ToDisplayString();
        var id = attribute.NamedArguments.FirstOrDefault(pair => pair.Key == "Id").Value.Value as string ?? type;
        var view = attribute.NamedArguments.FirstOrDefault(pair => pair.Key == "View").Value.Value as string;
        var menu = string.Join('/', (attribute.ConstructorArguments.FirstOrDefault().Value as string ?? "")
            .Split('/').Select(part => part.Trim()));
        var validBase = false;
        for (var ancestor = symbol.BaseType; ancestor is not null; ancestor = ancestor.BaseType)
        {
            validBase |= ScriptCompilation.Matches<EditorWindow>(ancestor);
        }
        if (!asset.IsEditorOnly && !editorOnly || !validBase || symbol.IsAbstract || symbol.IsGenericType || symbol.IsFileLocal ||
            symbol.ContainingType is not null || !symbol.InstanceConstructors.Any(c =>
                c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public) ||
            string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl) || menu.Split('/').Any(string.IsNullOrWhiteSpace) ||
            windows.Values.Any(item => item.MenuPath == menu || item.Id == type || item.TypeName == id) ||
            !windows.TryAdd(id, new(asset.Id, id, type, menu, tree.FilePath, view)))
        {
            var position = declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition;
            diagnostics.Add(ScriptDiagnostic.Localized("VM2040", "EditorWindowInvalid",
                position.Line + 1, position.Character + 1, true) with
            {
                ScriptId = asset.Id, FilePath = tree.FilePath, Length = declaration.Identifier.Span.Length
            });
        }
    }
}
