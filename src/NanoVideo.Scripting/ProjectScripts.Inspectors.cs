using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

public sealed partial class ProjectScripts
{
    private readonly List<InspectorRegistration> registrations = [];

    public InspectorCatalog Inspectors { get; private set; } = new([]);

    /// <summary>Resolves the editor that can draw a preview for this asset without loading project code.</summary>
    public InspectorRegistration? PreviewFor(AssetInfo asset) => Artifact.Build.PreviewFor(asset);

    private void RegisterInspector(ScriptAsset asset, SyntaxTree tree, ClassDeclarationSyntax declaration,
        INamedTypeSymbol symbol, AttributeData attribute)
    {
        if (attribute.ApplicationSyntaxReference is not { } location ||
            location.SyntaxTree != tree || !declaration.Span.Contains(location.Span))
        {
            return;
        }
        var drawer = ScriptCompilation.Matches<PropertyDrawerAttribute>(attribute.AttributeClass);
        var executable = symbol.AllInterfaces.Any(ScriptCompilation.Matches<IInspectorEditor>);
        string? target = null;
        var attributeType = false;
        var arguments = attribute.ConstructorArguments;
        var inherit = arguments.Length == 2 && arguments[1].Value is true;
        var field = arguments.Length == 2 ? arguments[1].Value as string : null;
        if (arguments.Length > 0 && arguments[0].Value is ITypeSymbol targetType &&
            (targetType.TypeKind == TypeKind.Class || drawer))
        {
            target = targetType.ToDisplayString();
            for (var type = targetType.BaseType; type is not null; type = type.BaseType)
            {
                if (type.ToDisplayString() == typeof(Attribute).FullName)
                {
                    attributeType = true;
                    break;
                }
            }
            if (target == typeof(EffectInstance).FullName)
            {
                target = null;
            }
            else if (drawer && field is not null)
            {
                // nameof and the original stable key identify the same field. Normalize them before checking for duplicate registrations.
                var candidates = new HashSet<string>();
                for (var owner = targetType; owner is not null; owner = owner.BaseType)
                {
                    foreach (var member in owner.GetMembers().OfType<IPropertySymbol>())
                    {
                        var input = member.GetAttributes().FirstOrDefault(data =>
                            ScriptCompilation.Matches<InputAttribute>(data.AttributeClass));
                        var key = input?.ConstructorArguments.FirstOrDefault().Value as string;
                        if (target == typeof(ClipTransform).FullName && member.Name is
                            nameof(ClipTransform.Position) or nameof(ClipTransform.Scale) or nameof(ClipTransform.Anchor)
                            or nameof(ClipTransform.Rotation) or nameof(ClipTransform.Opacity))
                        {
                            key = member.Name;
                        }
                        if (key is not null && (member.Name == field || key == field))
                        {
                            candidates.Add(key);
                        }
                    }
                }
                if (candidates.Count == 1)
                {
                    field = candidates.Single();
                }
                else
                {
                    target = null;
                }
            }
        }
        else if (arguments.Length > 0 && arguments[0].Value is int code &&
            ScriptCompilation.Matches<EffectRole>(arguments[0].Type) && Enum.IsDefined((EffectRole)code))
        {
            var role = (EffectRole)code;
            if (!drawer || field is not null && ComponentCatalog.Get(role).Parameters.Any(item => item.Key == field))
            {
                target = InspectorCatalog.Target(role);
            }
        }
        if (target is null || symbol.IsGenericType || symbol.IsAbstract || symbol.ContainingType is not null ||
            symbol.IsFileLocal || field is not null && string.IsNullOrWhiteSpace(field) ||
            !symbol.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public) ||
            drawer && !executable ||
            registrations.Any(item => item.Target == target && item.Field == field && item.Drawer == drawer))
        {
            var position = declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition;
            diagnostics.Add(ScriptDiagnostic.Localized(drawer ? "VM2033" : "VM2016",
                drawer ? "InspectorDrawerInvalid" : "ScriptCustomEditor",
                position.Line + 1, position.Character + 1, true) with
            {
                ScriptId = asset.Id, FilePath = tree.FilePath, Length = declaration.Identifier.Span.Length
            });
            return;
        }
        registrations.Add(new(asset.Id, symbol.ToDisplayString(), target, drawer, field, inherit, attributeType)
        {
            View = attribute.NamedArguments.FirstOrDefault(pair => pair.Key == "View").Value.Value as string,
            Executable = executable,
            Preview = !drawer && symbol.AllInterfaces.Any(ScriptCompilation.Matches<IInspectorPreview>)
        });
    }
}
