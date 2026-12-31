using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>Adapts asset JSON to the shared Inspector. List identities are local to one edit, never array indexes on disk.</summary>
public sealed class DataAssetFields
{
    private readonly Dictionary<string, JsonElement> original = [];
    private readonly ScriptPort[] fields;

    public DataAssetFields(Guid id, DataAssetSchema schema, JsonElement data)
    {
        fields = schema.Fields;
        Component = new(id, schema.ScriptId) { Fields = new() };
        if (data.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException(schema.TypeName);
        }
        original[""] = data;
        foreach (var field in fields)
        {
            if (data.TryGetProperty(field.Id, out var value))
            {
                Read(field, value);
            }
        }
        Binding = InspectorBinding.ForScript(
            new ComponentSchema(schema.ScriptId, schema.TypeName, schema.MenuPath ?? "", "", fields)
            {
                Metadata = new(schema.BaseTypes, null, [], null)
            }, Component, id);
    }

    public ScriptComponent Component { get; }
    public InspectorBinding Binding { get; }

    public static JsonElement Defaults(ScriptPort[] fields)
    {
        var schema = new DataAssetSchema(Guid.Empty, "", "", null, null, null, 0, fields, []);
        var state = new DataAssetFields(Guid.Empty, schema, JsonSerializer.SerializeToElement(new { }));
        return state.Write(state.Component);
    }

    private static bool TypedReference(ScriptPort port) =>
        port.ValueType?.StartsWith("NanoVideo.Core.Assets.AssetRef<", StringComparison.Ordinal) == true;

    private void Read(ScriptPort field, JsonElement value)
    {
        var key = field.Id;
        original[key] = value;
        var stored = Component.Fields!;
        if (field.Type == "List")
        {
            var elements = value.EnumerateArray().ToArray();
            stored.Lists[key] = elements.Select(_ => Guid.NewGuid()).ToArray();
            var i = 0;
            foreach (var child in ComponentValues.Children(field, stored))
            {
                Read(child, elements[i++]);
            }
        }
        else if (field.Type == "Composite")
        {
            foreach (var child in ComponentValues.Children(field, stored))
            {
                if (value.TryGetProperty(child.DeclaredId!, out var member))
                {
                    Read(child, member);
                }
            }
        }
        else if (field.Type == "Object")
        {
            var reference = TypedReference(field) ? value.GetProperty("Id") : value;
            var id = reference.GetGuid();
            if (id != Guid.Empty)
            {
                Component.Objects[key] = id;
            }
        }
        else if (field.ComponentDefault is not null)
        {
            var number = field.Type switch
            {
                "Color" => ComponentColor.Unpack(value.GetUInt32()),
                "Vector2" => new PropertyValue(value.Deserialize<Vector2>()),
                "Vector3" => new PropertyValue(value.Deserialize<Vector3>()),
                _ => new PropertyValue(value.GetDouble())
            };
            Validate(field, number);
            Component.Parameters[key] = number;
        }
        else
        {
            var text = field.Type == "Boolean" ? value.GetBoolean() ? "true" : "false" : value.GetString();
            var literal = new ComponentLiteral(field.Type, text ?? "");
            if (!ComponentValues.Valid(field, literal))
            {
                throw ComponentValues.Invalid(field);
            }
            stored.Values[key] = literal;
        }
    }

    private static void Validate(ScriptPort field, PropertyValue value)
    {
        if (value.Count != field.ComponentDefault?.Count || !value.IsValid || !CompiledScript.WithinRange(value, field) ||
            field.ValueType == "int" && (!double.IsInteger(value.X) || value.X is < int.MinValue or > int.MaxValue) ||
            field.ValueType == "float" && !float.IsFinite((float)value.X))
        {
            throw ComponentValues.Invalid(field);
        }
    }

    public JsonElement Write(ScriptComponent component)
    {
        var root = Copy("");
        foreach (var field in fields)
        {
            root[field.Id] = Encode(component, field);
        }
        return JsonSerializer.SerializeToElement(root);
    }

    private JsonObject Copy(string path) => original.TryGetValue(path, out var value)
        ? JsonSerializer.Deserialize<JsonObject>(value) ?? throw new JsonException(path)
        : new();

    private JsonNode Encode(ScriptComponent component, ScriptPort field)
    {
        if (field.Type == "List")
        {
            var result = new JsonArray();
            foreach (var child in ComponentValues.Children(field, component.Fields))
            {
                result.Add(Encode(component, child));
            }
            return result;
        }
        if (field.Type == "Composite")
        {
            var result = Copy(field.Id);
            foreach (var child in ComponentValues.Children(field, component.Fields))
            {
                result[child.DeclaredId!] = Encode(component, child);
            }
            return result;
        }
        if (field.Type == "Object")
        {
            var id = component.Objects.GetValueOrDefault(field.Id);
            return TypedReference(field) ? new JsonObject { ["Id"] = id } : JsonValue.Create(id);
        }
        if (field.ComponentDefault is { } fallback)
        {
            var value = component.Parameters.GetValueOrDefault(field.Id, fallback);
            Validate(field, value);
            return field.Type switch
            {
                "Vector2" => JsonValue.Create(value.Vector)!,
                "Vector3" => JsonValue.Create(value.Vector3)!,
                "Color" => JsonValue.Create(ComponentColor.Pack(value)),
                _ when field.ValueType == "int" => JsonValue.Create((int)value.X),
                _ when field.ValueType == "float" => JsonValue.Create((float)value.X),
                _ => JsonValue.Create(value.X)
            };
        }
        var literal = ComponentValues.Read(component.Fields, field);
        return field.Type == "Boolean" ? JsonValue.Create(literal.Value == "true") : JsonValue.Create(literal.Value);
    }
}
