using System.Collections;
using System.Reflection;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

// Build the binding table once per compiled version. Keep project types and reflection handles in the script process and out of the descriptor cache.
internal sealed class CompiledComponentField
{
    private readonly Type type;
    private readonly ScriptPort field;
    private readonly PropertyInfo? property;
    private readonly CompiledComponentField[] children;

    internal CompiledComponentField(Type owner, ScriptPort field)
    {
        this.field = field;
        if (field.Member.Length != 0)
        {
            property = owner.GetProperty(field.Member)!;
        }
        type = property?.PropertyType ?? owner;
        var childType = field.Type == "List" ? type.GetElementType() ?? type.GenericTypeArguments[0] : type;
        children = field.Children?.Select(child => new CompiledComponentField(childType, child)).ToArray() ?? [];
    }

    internal void Assign(object instance, ComponentInputs inputs, Dictionary<string, PropertyValue> numbers)
    {
        property!.SetValue(instance, Value(field.Id, inputs, numbers));
    }

    internal void Collect(object instance, InspectorRequest request, Dictionary<string, InspectorValue> changes)
    {
        Collect(field.Id, property!.GetValue(instance), request, changes);
    }

    private void Collect(string key, object? value, InspectorRequest request, Dictionary<string, InspectorValue> changes)
    {
        if (value is null)
        {
            throw ComponentValues.Invalid(field);
        }
        if (field.Type == "Composite")
        {
            foreach (var child in children)
            {
                child.Collect(ComponentValues.Child(key, child.field.Id), child.property!.GetValue(value), request, changes);
            }
            return;
        }
        if (field.Type == "List")
        {
            var order = ComponentValues.Items(request.Inputs.Fields, key);
            if (value is not IList items || items.Count != order.Length)
            {
                throw ComponentValues.Invalid(field);
            }
            for (var i = 0; i < order.Length; i++)
            {
                children[0].Collect(ComponentValues.Child(key, order[i].ToString("N")), items[i], request, changes);
            }
            return;
        }
        var current = value switch
        {
            double number => new InspectorValue(Number: number),
            VideoTime time => new InspectorValue(Number: time.TotalSeconds),
            Vector2 vector => new InspectorValue(Number: new(vector)),
            Vector3 triple => new InspectorValue(Number: new(triple)),
            uint color => new InspectorValue(Number: ComponentColor.Unpack(color)),
            Guid reference => new InspectorValue(Reference: reference),
            float[] samples => new InspectorValue(Series: samples),
            bool flag => new InspectorValue(Literal: new("Boolean", flag ? "true" : "false")),
            string text => new InspectorValue(Literal: new("String", text)),
            Enum item => new InspectorValue(Literal: new("Enum", item.ToString())),
            _ => throw ComponentValues.Invalid(field)
        };
        var before = request.Values[key];
        if (current != before && !(current.Series is { } list && before.Series is { } old && list.SequenceEqual(old)))
        {
            changes.Add(key, current);
        }
    }

    private object Value(string key, ComponentInputs inputs, Dictionary<string, PropertyValue> numbers)
    {
        if (field.Type == "Composite")
        {
            var value = Activator.CreateInstance(type)!;
            foreach (var child in children)
            {
                var path = ComponentValues.Child(key, child.field.Id);
                child.property!.SetValue(value, child.Value(path, inputs, numbers));
            }
            return value;
        }
        if (field.Type == "List")
        {
            var order = ComponentValues.Items(inputs.Fields, key);
            var element = children[0];
            var list = type.IsArray ? Array.CreateInstance(element.type, order.Length) : (IList)Activator.CreateInstance(type)!;
            var seen = new HashSet<Guid>();
            for (var index = 0; index < order.Length; index++)
            {
                var id = order[index];
                if (id == Guid.Empty || !seen.Add(id))
                {
                    throw ComponentValues.Invalid(field);
                }
                var value = element.Value(ComponentValues.Child(key, id.ToString("N")), inputs, numbers);
                if (type.IsArray)
                {
                    list[index] = value;
                }
                else
                {
                    list.Add(value);
                }
            }
            return list;
        }
        if (field.ComponentDefault is { } initial)
        {
            var value = numbers.GetValueOrDefault(key, initial);
            if (!value.IsValid || value.Count != initial.Count || !CompiledScript.WithinRange(value, field))
            {
                throw ComponentValues.Invalid(field);
            }
            numbers[key] = value;
            if (type == typeof(VideoTime))
            {
                return VideoTime.FromSeconds(value.Scalar);
            }
            return field.Type switch
            {
                "Color" => ComponentColor.Pack(value),
                "Vector2" => value.Vector,
                "Vector3" => value.Vector3,
                _ => value.Scalar
            };
        }
        if (field.Type == "Object")
        {
            return inputs.Objects.GetValueOrDefault(key);
        }
        if (field.Type == "Series")
        {
            return inputs.Series.GetValueOrDefault(key) ?? [];
        }
        var text = ComponentValues.Read(inputs.Fields, field with { Id = key }).Value;
        return field.Type switch
        {
            "String" => text,
            "Boolean" => text == "true",
            "Enum" => Enum.Parse(type, text),
            _ => throw ComponentValues.Invalid(field)
        };
    }
}
