using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

public sealed partial class ProjectScripts
{
    private readonly Dictionary<string, DataAssetSchema> dataAssets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImporterSchema> importers = new(StringComparer.Ordinal);
    private readonly List<MenuItemSchema> menuItems = [];

    public IReadOnlyDictionary<string, DataAssetSchema> DataAssets => dataAssets;
    public IReadOnlyDictionary<string, ImporterSchema> Importers => importers;
    public IReadOnlyList<MenuItemSchema> MenuItems => menuItems;

    partial void SaveExtensions(ref ScriptBuild build)
    {
        build = build with
        {
            DataAssets = [.. dataAssets.Values],
            Importers = [.. importers.Values],
            MenuItems = [.. menuItems],
            Diagnostics = Diagnostics
        };
    }

    partial void RestoreExtensions(ScriptBuild build)
    {
        foreach (var item in build.DataAssets)
        {
            AddAsset(item);
        }
        foreach (var item in build.Importers)
        {
            AddImporter(item);
        }
        foreach (var item in build.MenuItems)
        {
            AddMenu(item);
        }
    }

    private void InvalidExtension(Guid scriptId, string key, Location? location = null)
    {
        var point = location?.GetLineSpan().StartLinePosition ?? default;
        var code = key switch
        {
            "AssetInvalid" => "VM2050",
            "ImporterInvalid" => "VM2051",
            _ => "VM2052"
        };
        diagnostics.Add(ScriptDiagnostic.Localized(code, "ScriptExtension." + key, point.Line + 1,
            point.Character + 1, true) with
        {
            ScriptId = scriptId,
            FilePath = location?.SourceTree?.FilePath ?? Scripts.FirstOrDefault(item => item.Id == scriptId)?.Path,
            Length = location?.SourceSpan.Length ?? 1
        });
    }

    private void AddAsset(DataAssetSchema item, Location? location = null)
    {
        if (item.Id == EventScoreAsset.TYPE_ID || dataAssets.Values.Any(existing =>
                existing.TypeName == item.TypeName || item.MenuPath is not null && existing.MenuPath == item.MenuPath)
            || !dataAssets.TryAdd(item.Id, item))
        {
            InvalidExtension(item.ScriptId, "AssetInvalid", location);
        }
    }

    private void AddImporter(ImporterSchema item, Location? location = null)
    {
        if (importers.Values.Any(existing => existing.Extensions.Intersect(item.Extensions).Any()) ||
            !importers.TryAdd(item.Id, item))
        {
            InvalidExtension(item.ScriptId, "ImporterInvalid", location);
        }
    }

    private void AddMenu(MenuItemSchema item, Location? location = null)
    {
        if (menuItems.Any(existing => existing.Validate == item.Validate &&
            (existing.Path == item.Path || !item.Validate && (existing.Path.StartsWith(item.Path + "/", StringComparison.Ordinal)
                || item.Path.StartsWith(existing.Path + "/", StringComparison.Ordinal)
                || item.Shortcut is not null && string.Equals(item.Shortcut, existing.Shortcut, StringComparison.OrdinalIgnoreCase)))))
        {
            InvalidExtension(item.ScriptId, "MenuInvalid", location);
            return;
        }
        menuItems.Add(item);
    }

    partial void DiscoverTypes(ScriptAsset asset, SyntaxTree tree, ClassDeclarationSyntax declaration, INamedTypeSymbol symbol, CSharpCompilation compilation)
    {
        foreach (var method in symbol.GetMembers().OfType<IMethodSymbol>())
        {
            foreach (var menu in method.GetAttributes().Where(item => ScriptCompilation.Matches<MenuItemAttribute>(item.AttributeClass)))
            {
                if (menu.ApplicationSyntaxReference is { } reference && reference.SyntaxTree == tree &&
                    declaration.Span.Contains(reference.Span))
                {
                    RegisterMenu(asset, method, menu);
                }
            }
        }
        if (symbol.DeclaringSyntaxReferences.FirstOrDefault() is not { } source || source.SyntaxTree != tree ||
            source.Span != declaration.Span)
        {
            return;
        }
        var hierarchy = new List<INamedTypeSymbol>();
        for (var parent = symbol; parent is { SpecialType: SpecialType.None }; parent = parent.BaseType)
        {
            hierarchy.Add(parent);
        }
        var attributes = symbol.GetAttributes();
        var menuAttribute = attributes.FirstOrDefault(item => ScriptCompilation.Matches<CreateAssetMenuAttribute>(item.AttributeClass));
        var importer = attributes.FirstOrDefault(item => ScriptCompilation.Matches<ScriptedImporterAttribute>(item.AttributeClass));
        var isAsset = hierarchy.Any(ScriptCompilation.Matches<DataAsset>);
        if (menuAttribute is null && importer is null && (!isAsset || symbol.IsAbstract))
        {
            return;
        }
        var type = symbol.ToDisplayString();
        var location = declaration.Identifier.GetLocation();
        var invalidType = symbol.IsGenericType || symbol.ContainingType is not null || symbol.IsAbstract ||
            symbol.IsFileLocal || !symbol.InstanceConstructors.Any(ctor =>
                ctor.Parameters.Length == 0 && ctor.DeclaredAccessibility == Accessibility.Public);
        ScriptPort[] Fields()
        {
            var errors = new List<ScriptDiagnostic>();
            var fields = new ScriptCompilation(compilation, declaration).AssetFields(hierarchy, errors);
            diagnostics.AddRange(errors.Select(error => error with { FilePath = tree.FilePath, ScriptId = asset.Id }));
            return fields;
        }
        if (importer is not null)
        {
            var id = Named(importer, "Id") as string ?? type;
            if (invalidType || (!asset.IsEditorOnly && !editorOnly) || !hierarchy.Any(ScriptCompilation.Matches<ScriptedImporter>) ||
                menuAttribute is not null || !ValidId(id) ||
                importer.ConstructorArguments is not [{ Value: int version }, { Kind: TypedConstantKind.Array, IsNull: false } values] ||
                version < 1 || values.Values.Length == 0)
            {
                InvalidExtension(asset.Id, "ImporterInvalid", location);
                return;
            }
            var extensions = values.Values.Select(value => "." + (value.Value as string ?? "")
                .Trim().TrimStart('.').ToLowerInvariant()).Distinct().ToArray();
            if (extensions.Any(ext => ext.Length < 2 || ext.Skip(1).Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))))
            {
                InvalidExtension(asset.Id, "ImporterInvalid", location);
                return;
            }
            AddImporter(new(asset.Id, id, type, version, extensions, Fields(), Named(importer, "Preprocess") is true), location);
            return;
        }
        var key = Named(menuAttribute, "Id") as string ?? type;
        var menuPath = menuAttribute is null ? null : NormalizePath(Named(menuAttribute, "MenuName") as string ??
            menuAttribute.ConstructorArguments.FirstOrDefault().Value as string ?? symbol.Name);
        var fileName = Named(menuAttribute, "FileName") as string;
        var icon = Named(menuAttribute, "Icon") as string;
        if (!isAsset || invalidType || !ValidId(key) || menuPath is not null && !ValidPath(menuPath) ||
            fileName is not null && (!ValidId(fileName) || fileName.Contains('/') || fileName.Contains('\\')) ||
            icon is not null && (!ValidId(icon) || icon.Contains(':') || icon.Contains('\\') ||
                icon.Split('/').Any(segment => segment is "" or ".." or ".")))
        {
            InvalidExtension(asset.Id, "AssetInvalid", location);
            return;
        }
        AddAsset(new(asset.Id, key, type, menuPath, fileName, icon, Named(menuAttribute, "Order") as int? ?? 0,
            Fields(), [.. hierarchy.Skip(1).Select(item => item.ToDisplayString())]), location);
    }

    private static object? Named(AttributeData? attribute, string name) =>
        attribute?.NamedArguments.FirstOrDefault(pair => pair.Key == name).Value.Value;

    private static string NormalizePath(string path) => string.Join('/', path.Split('/').Select(part => part.Trim()));

    private static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id) && !id.Any(char.IsControl);

    private static bool ValidPath(string path) => path.Split('/').All(ValidId);

    private void RegisterMenu(ScriptAsset asset, IMethodSymbol method, AttributeData marker)
    {
        var args = marker.ConstructorArguments;
        var path = NormalizePath(args.FirstOrDefault().Value as string ?? "");
        var validate = Named(marker, "Validate") as bool? ?? (args.Length > 1 && args[1].Value is true);
        var priority = Named(marker, "Priority") as int? ?? (args.Length > 2 && args[2].Value is int order ? order : 1000);
        var shortcut = Named(marker, "Shortcut") as string;
        var owner = method.ContainingType;
        if ((!asset.IsEditorOnly && !editorOnly) || owner.IsGenericType || owner.IsFileLocal || owner.ContainingType is not null ||
            !method.IsStatic || method.MethodKind != MethodKind.Ordinary || method.IsGenericMethod || method.IsAsync ||
            method.ReturnsByRef || method.ReturnsByRefReadonly ||
            (validate ? method.ReturnType.SpecialType != SpecialType.System_Boolean :
                !method.ReturnsVoid && !ScriptCompilation.Matches<NanoVideo.Core.Scripting.EditorChangeSet>(method.ReturnType)) ||
            method.Parameters.Length > 1 || method.Parameters is [var parameter] &&
                (parameter.RefKind != RefKind.None || !ScriptCompilation.Matches<MenuCommand>(parameter.Type)) ||
            !ValidPath(path) || !path.Contains('/') || path.StartsWith("CONTEXT/", StringComparison.Ordinal) &&
                (path.Split('/').Length < 3 || shortcut is not null) ||
            shortcut is not null && (validate || !ValidId(shortcut)))
        {
            InvalidExtension(asset.Id, "MenuInvalid", method.Locations.FirstOrDefault());
            return;
        }
        AddMenu(new(asset.Id, owner.ToDisplayString(), method.Name, path, validate, method.Parameters.Length == 1,
            priority, shortcut), method.Locations.FirstOrDefault());
    }
}
