using System.Globalization;
using Microsoft.CodeAnalysis;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed partial class ScriptCompilation
{
    private static bool IsInspectorAttribute(AttributeData data) =>
        Matches<HorizontalGroupAttribute>(data.AttributeClass) || Matches<PresetAttribute>(data.AttributeClass) ||
        Matches<ShowIfAttribute>(data.AttributeClass) || Matches<EnableIfAttribute>(data.AttributeClass);

    private ScriptDiagnostic FieldError(ISymbol symbol, string id, string messageId)
    {
        var location = symbol.Locations.FirstOrDefault();
        var offset = location?.SourceTree == node.SyntaxTree ? location.SourceSpan.Start : node.Identifier.SpanStart;
        return DiagnosticAt(offset, id, messageId, true);
    }

    private InspectorButton[] ReadButtons(IEnumerable<INamedTypeSymbol> hierarchy, List<ScriptDiagnostic> errors)
    {
        List<InspectorButton> commands = [];
        foreach (var method in hierarchy.SelectMany(type => type.GetMembers().OfType<IMethodSymbol>()))
        {
            if (Find<ButtonAttribute>(method.GetAttributes()) is not { } attribute)
            {
                continue;
            }
            var label = attribute.ConstructorArguments.FirstOrDefault().Value as string ?? method.Name;
            if (method is not { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public,
                    IsStatic: false, ReturnsVoid: true, IsGenericMethod: false, IsAsync: false, Parameters.Length: 0 }
                || string.IsNullOrWhiteSpace(label) || commands.Any(item => item.Member == method.Name))
            {
                errors.Add(FieldError(method, "VM2031", "InspectorButtonInvalid"));
                continue;
            }
            commands.Add(new(method.Name, label));
        }
        return [.. commands];
    }

    private ScriptPort? ReadField(ITypeSymbol type, string id, string name, string member,
        HashSet<ITypeSymbol> parents, List<ScriptDiagnostic> errors, CancellationToken token)
    {
        ScriptPort Basic(string kind, string? literal = null) =>
            new(id, name, kind, false, member) { LiteralDefault = literal, ValueType = type.ToDisplayString() };
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
                return Basic("Boolean", "false");
            case SpecialType.System_String:
                return Basic("String", "");
            case SpecialType.System_Double:
                return Basic("Number");
            case SpecialType.System_UInt32:
                return Basic("Color");
        }
        if (Matches<Vector2>(type) || Matches<Vector3>(type))
        {
            return Basic(type.Name);
        }
        if (Matches<VideoTime>(type))
        {
            return Basic("Number") with { Widget = "time" };
        }
        if (IsAssetNumber(type))
        {
            return Basic("Number");
        }
        if (Matches<Guid>(type) || IsAssetReference(type))
        {
            return Basic("Object");
        }
        if (!readingAsset && type is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Single })
        {
            return Basic("Series");
        }
        if (type.TypeKind == TypeKind.Enum)
        {
            var members = type.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue)
                .Select(field => field.Name).ToArray();
            return members.Length == 0 ? null : Basic("Enum", members[0]) with { Choices = members };
        }
        var element = type switch
        {
            IArrayTypeSymbol { Rank: 1 } array => array.ElementType,
            INamedTypeSymbol { TypeArguments: [var item] } list when list.OriginalDefinition.ToDisplayString() ==
                "System.Collections.Generic.List<T>" => item,
            _ => null
        };
        if (element is not null)
        {
            var item = ReadField(element, "item", name, "", parents, errors, token);
            return item is null ? null : Basic("List") with { Children = [item] };
        }
        if (type is not INamedTypeSymbol { IsAbstract: false, TypeKind: TypeKind.Class or TypeKind.Struct } value ||
            !readingAsset && !SymbolEqualityComparer.Default.Equals(value.ContainingAssembly, Compilation.Assembly) ||
            !value.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public) ||
            !value.GetAttributes().Any(attr => attr.AttributeClass?.ToDisplayString() == "System.SerializableAttribute") ||
            !parents.Add(value.OriginalDefinition))
        {
            return null;
        }
        var hierarchy = new List<INamedTypeSymbol>();
        for (var current = value; current is { SpecialType: SpecialType.None }; current = current.BaseType)
        {
            hierarchy.Add(current);
        }
        var fields = ReadPorts(hierarchy, true, errors, parents, token);
        parents.Remove(value.OriginalDefinition);
        return fields.Length == 0 ? null : Basic("Composite") with { Children = fields };
    }

    private static ComponentLiteral? Literal(ITypeSymbol target, TypedConstant value)
    {
        if (target.SpecialType == SpecialType.System_String && value.Value is string text)
        {
            return new("String", text);
        }
        if (target.SpecialType == SpecialType.System_Boolean && value.Value is bool flag)
        {
            return new("Boolean", flag ? "true" : "false");
        }
        if (target.TypeKind == TypeKind.Enum && SymbolEqualityComparer.Default.Equals(value.Type, target))
        {
            var choice = target.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(field =>
                field.HasConstantValue && Equals(field.ConstantValue, value.Value));
            return choice is null ? null : new("Enum", choice.Name);
        }
        if ((target.SpecialType == SpecialType.System_Double || Matches<VideoTime>(target)) &&
            value.Kind == TypedConstantKind.Primitive &&
            value.Value is double or float or int or long or short or byte or uint or ulong)
        {
            var scalar = Convert.ToDouble(value.Value, CultureInfo.InvariantCulture);
            return double.IsFinite(scalar) ? new("Number", scalar.ToString("R", CultureInfo.InvariantCulture)) : null;
        }
        return null;
    }

    private void Decorate(List<ScriptPort> ports, Dictionary<string, IPropertySymbol> symbols, List<ScriptDiagnostic> errors)
    {
        for (var i = 0; i < ports.Count; i++)
        {
            var port = ports[i];
            var symbol = symbols[port.Member];
            if (port.Children is not null && ports.Any(other =>
                other.Id.StartsWith(port.Id + "/", StringComparison.Ordinal)))
            {
                errors.Add(FieldError(symbol, "VM2030", "InspectorFieldInvalid"));
            }
            var attributes = symbol.GetAttributes();
            var horizontal = Find<HorizontalGroupAttribute>(attributes);
            var group = horizontal?.ConstructorArguments.FirstOrDefault().Value as string;
            if (horizontal is not null && string.IsNullOrWhiteSpace(group) || port.IsOutput && attributes.Any(IsInspectorAttribute))
            {
                errors.Add(FieldError(symbol, "VM2030", "InspectorFieldInvalid"));
            }
            List<InspectorPreset> presets = [];
            foreach (var attribute in attributes.Where(a => Matches<PresetAttribute>(a.AttributeClass)))
            {
                if (attribute.ConstructorArguments is not [{ Value: string label }, var value] ||
                    string.IsNullOrWhiteSpace(label) || presets.Any(p => p.Label == label) ||
                    Literal(symbol.Type, value) is not { } literal ||
                    literal.Type == "Number" && double.TryParse(literal.Value, CultureInfo.InvariantCulture, out var amount) &&
                    (amount < port.Minimum || amount > port.Maximum))
                {
                    errors.Add(FieldError(symbol, "VM2030", "InspectorFieldInvalid"));
                    continue;
                }
                presets.Add(new(label, literal));
            }
            var bases = new List<string>();
            for (var parent = symbol.Type.BaseType; parent is { SpecialType: SpecialType.None }; parent = parent.BaseType)
            {
                bases.Add(parent.ToDisplayString());
            }
            var custom = attributes.Where(a => !Matches<InputAttribute>(a.AttributeClass) &&
                    !Matches<OutputAttribute>(a.AttributeClass) && !Matches<RangeAttribute>(a.AttributeClass))
                .Select(a => a.AttributeClass?.ToDisplayString()).OfType<string>().ToArray();
            ports[i] = port with
            {
                ValueType = symbol.Type.ToDisplayString(),
                ValueBases = bases.Count == 0 ? null : [.. bases],
                Attributes = custom.Length > 0 ? custom : null,
                ShowIf = Resolve(Find<ShowIfAttribute>(attributes)),
                EnableIf = Resolve(Find<EnableIfAttribute>(attributes)),
                HorizontalGroup = group,
                Presets = presets.Count == 0 ? null : [.. presets]
            };

            InspectorCondition? Resolve(AttributeData? attribute)
            {
                if (attribute is null)
                {
                    return null;
                }
                if (attribute.ConstructorArguments is [{ Value: string member }, var expected] &&
                    ports.FirstOrDefault(p => p.Member == member && !p.IsOutput) is { } dependency)
                {
                    var literal = expected.IsNull && dependency.Type == "Boolean"
                        ? new ComponentLiteral("Boolean", "true") : Literal(symbols[member].Type, expected);
                    if (literal is not null)
                    {
                        return new(dependency.Id, literal);
                    }
                }
                errors.Add(FieldError(symbol, "VM2032", "InspectorConditionInvalid"));
                return null;
            }
        }
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in ports)
        {
            Visit(port);
        }

        void Visit(ScriptPort port)
        {
            if (active.Contains(port.Id))
            {
                errors.Add(FieldError(symbols[port.Member], "VM2032", "InspectorConditionInvalid"));
                return;
            }
            if (!visited.Add(port.Id))
            {
                return;
            }
            active.Add(port.Id);
            foreach (var item in new[] { port.ShowIf, port.EnableIf }.OfType<InspectorCondition>())
            {
                Visit(ports.First(p => p.Id == item.Key));
            }
            active.Remove(port.Id);
        }
    }
}
