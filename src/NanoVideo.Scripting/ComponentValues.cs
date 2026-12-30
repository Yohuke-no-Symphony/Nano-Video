using System.Globalization;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

/// <summary>Maps static descriptions to instance values. Element paths use persistent IDs so reordering preserves existing parameters, curves and bindings.</summary>
public static class ComponentValues
{
    public static string Child(string parent, string id) => parent + "/" +
        id.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    public static Guid[] Items(ComponentFields? fields, string key) => fields?.Lists.GetValueOrDefault(key) ?? [];

    public static IEnumerable<ScriptPort> Children(ScriptPort parent, ComponentFields? fields)
    {
        if (parent.Children is not { Length: > 0 } children)
        {
            yield break;
        }
        if (parent.Type == "List")
        {
            var seen = new HashSet<Guid>();
            foreach (var id in Items(fields, parent.Id))
            {
                if (id == Guid.Empty || !seen.Add(id))
                {
                    throw Invalid(parent);
                }
                yield return children[0] with { Id = Child(parent.Id, id.ToString("N")) };
            }
            yield break;
        }
        foreach (var item in children)
        {
            yield return item with
            {
                Id = Child(parent.Id, item.Id),
                DeclaredId = item.Id,
                ShowIf = Path(item.ShowIf),
                EnableIf = Path(item.EnableIf)
            };
        }
        InspectorCondition? Path(InspectorCondition? condition) => condition is null ? null :
            condition with { Key = Child(parent.Id, condition.Key) };
    }

    public static IEnumerable<ScriptPort> Expand(IEnumerable<ScriptPort> fields, ComponentFields? values,
        bool includeGroups = false)
    {
        foreach (var field in fields)
        {
            if (field.Children is null || includeGroups)
            {
                yield return field;
            }
            if (field.Children is not null)
            {
                foreach (var item in Expand(Children(field, values), values, includeGroups))
                {
                    yield return item;
                }
            }
        }
    }

    public static bool Valid(ScriptPort field, ComponentLiteral? value) =>
        value is { Value: not null } && field.Type == value.Type && value.Type switch
        {
            "String" => true,
            "Boolean" => value.Value is "true" or "false",
            "Enum" => field.Choices?.Contains(value.Value, StringComparer.Ordinal) == true,
            "Number" => double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                double.IsFinite(number) && !(number < field.Minimum || number > field.Maximum),
            _ => false
        };

    public static ComponentLiteral Read(ComponentFields? fields, ScriptPort field) =>
        fields?.Values.GetValueOrDefault(field.Id) is { } value && Valid(field, value) ? value :
            new(field.Type, field.LiteralDefault ?? "");

    public static bool Matches(ScriptComponent component, InspectorCondition? condition, IReadOnlyList<ScriptPort> fields)
    {
        if (condition is null)
        {
            return true;
        }
        var source = fields.FirstOrDefault(item => item.Id == condition.Key);
        if (source is null)
        {
            return false;
        }
        if (source.Type == "Number")
        {
            var value = component.Parameters.GetValueOrDefault(source.Id, source.DefaultValue);
            return value.Count == 1 && value.X == double.Parse(condition.Value.Value, CultureInfo.InvariantCulture);
        }
        return Read(component.Fields, source) == condition.Value;
    }

    public static ScriptComponent Set(ScriptComponent component, ScriptPort field, ComponentLiteral value)
    {
        if (!Valid(field, value))
        {
            throw Invalid(field);
        }
        if (field.Type == "Number")
        {
            return component with
            {
                Parameters = new(component.Parameters) { [field.Id] = double.Parse(value.Value, CultureInfo.InvariantCulture) }
            };
        }
        var fields = component.Fields ?? new();
        return component with { Fields = fields with { Values = new(fields.Values) { [field.Id] = value } } };
    }

    public static ScriptComponent Insert(ScriptComponent component, ScriptPort field, Guid id, int? index = null)
    {
        var items = Items(component.Fields, field.Id).ToList();
        if (field.Type != "List" || id == Guid.Empty || items.Contains(id) || index < 0 || index > items.Count)
        {
            throw Invalid(field);
        }
        items.Insert(index ?? items.Count, id);
        return ReplaceList(component, field.Id, [.. items]);
    }

    public static ScriptComponent Move(ScriptComponent component, ScriptPort field, Guid id, int index)
    {
        var items = Items(component.Fields, field.Id).ToList();
        if (field.Type != "List" || index < 0 || index >= items.Count || !items.Remove(id))
        {
            throw Invalid(field);
        }
        items.Insert(index, id);
        return ReplaceList(component, field.Id, [.. items]);
    }

    public static ScriptComponent Remove(ScriptComponent component, ScriptPort field, Guid id)
    {
        var items = Items(component.Fields, field.Id).ToList();
        if (field.Type != "List" || !items.Remove(id))
        {
            throw Invalid(field);
        }
        var current = Without(component, Child(field.Id, id.ToString("N")), true, removeItem: true);
        return ReplaceList(current, field.Id, [.. items]);
    }

    public static ScriptComponent Reset(ScriptComponent component, ScriptPort field) =>
        Without(component, field.Id, field.Children is not null);

    private static ScriptComponent ReplaceList(ScriptComponent component, string key, Guid[] items)
    {
        var fields = component.Fields ?? new();
        return component with { Fields = fields with { Lists = new(fields.Lists) { [key] = items } } };
    }

    private static ScriptComponent Without(ScriptComponent component, string key, bool descendants, bool removeItem = false)
    {
        bool Match(string name) => name == key || descendants && name.StartsWith(key + "/", StringComparison.Ordinal);
        Dictionary<string, T> Filter<T>(Dictionary<string, T> source) =>
            source.Keys.Any(Match) ? source.Where(kvp => !Match(kvp.Key)).ToDictionary() : source;
        var fields = component.Fields;
        return component with
        {
            Fields = fields is null ? null : new()
            {
                Values = Filter(fields.Values), Lists = removeItem ? Filter(fields.Lists) : fields.Lists
            },
            Objects = Filter(component.Objects), Series = Filter(component.Series), Parameters = Filter(component.Parameters),
            Curves = removeItem ? component.Curves.Where(curve => !Match(curve.Property)).ToArray() : component.Curves,
            Music = removeItem ? Filter(component.Music) : component.Music
        };
    }

    internal static InvalidDataException Invalid(ScriptPort port) =>
        new(LanguageCatalog.Format("ComponentInvalid", port.Name));
}
