using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace NanoVideo.Core.Projects;

public static class TextStyles
{
    private static readonly Dictionary<string, PropertyInfo> fields = typeof(TextStyle).GetProperties().ToDictionary(p => p.Name);

    public static bool CharacterField(string name) => name is not (nameof(TextStyle.WrapMode) or nameof(TextStyle.LineHeight)
        or nameof(TextStyle.ShrinkToFit) or nameof(TextStyle.ReferenceWidth) or nameof(TextStyle.ReferenceHeight)
        or nameof(TextStyle.Match) or nameof(TextStyle.Alignment) or nameof(TextStyle.VerticalAlignment)
        or nameof(TextStyle.MarginLeft) or nameof(TextStyle.MarginRight) or nameof(TextStyle.MarginVertical));

    private static T Copy<T>(T target, TextStyle source, IEnumerable<string> names) where T : TextStyle
    {
        foreach (var name in names)
        {
            if (fields.TryGetValue(name, out var field))
            {
                field.SetValue(target, field.GetValue(source));
            }
        }
        return target;
    }

    public static HashSet<string> MixedFields(IEnumerable<TextStyle> styles)
    {
        using var items = styles.GetEnumerator();
        HashSet<string> mixed = [];
        if (items.MoveNext())
        {
            var first = items.Current;
            while (items.MoveNext())
            {
                foreach (var (name, property) in fields)
                {
                    if (!mixed.Contains(name) && !Equals(property.GetValue(first), property.GetValue(items.Current)))
                    {
                        mixed.Add(name);
                    }
                }
            }
        }
        return mixed;
    }

    public static TextStyle Snapshot(TextStyle text) => Copy(new TextStyle(), text, fields.Keys);

    public static TextLayer Apply(TextLayer layer, TextStyle style, Guid? link = null) =>
        Copy(layer with { StyleId = link, Overrides = [] }, style, fields.Keys);

    public static TextLayer Resolve(TextLayer layer, ProjectResource[] resources)
    {
        if (layer.StyleId is { } id && resources.FirstOrDefault(r => r.Id == id && !r.Missing && r.Extension == ".nvstyle") is { } item)
        {
            try
            {
                if (JsonSerializer.Deserialize<TextStyleAsset>(item.Source)?.Style is { } style)
                {
                    return Copy(layer with { }, style, fields.Keys.Except(layer.Overrides));
                }
            }
            catch (JsonException)
            {
                // Retain the appearance captured at link time while the preset is unavailable.
            }
        }
        return layer;
    }

    public static TextStyle At(TextLayer layer, int offset)
    {
        if (layer.Runs.Length == 0)
        {
            return layer;
        }
        var style = Snapshot(layer);
        foreach (var run in layer.Runs.Where(r => r.Start <= offset && offset < r.End))
        {
            Copy(style, run.Style, run.Fields.Where(CharacterField));
        }
        return style;
    }

    public static TextLayer Change(TextLayer layer, TextStyle style, string[] names, int start = 0, int end = 0)
    {
        if (start != end && names.All(CharacterField))
        {
            (start, end) = Range(layer.Content, start, end);
            if (start == end)
            {
                return layer;
            }
            var cleared = Clear(layer, start, end, names);
            return cleared with { Runs = [.. cleared.Runs, new(start, end, Snapshot(style), names)] };
        }
        return Copy(layer with { Overrides = layer.StyleId is null ? [] : layer.Overrides.Union(names).ToArray() }, style, names);
    }

    public static TextLayer Clear(TextLayer layer, int start, int end, string[]? names = null)
    {
        (start, end) = Range(layer.Content, start, end);
        List<TextStyleOverride> result = [];
        foreach (var run in layer.Runs)
        {
            if (run.End <= start || run.Start >= end)
            {
                result.Add(run);
                continue;
            }
            if (run.Start < start)
            {
                result.Add(run with { End = start });
            }
            if (names is not null && run.Fields.Except(names).ToArray() is { Length: > 0 } kept)
            {
                result.Add(run with { Start = Math.Max(start, run.Start), End = Math.Min(end, run.End), Fields = kept });
            }
            if (run.End > end)
            {
                result.Add(run with { Start = end });
            }
        }
        return layer with { Runs = [.. result] };
    }

    private static (int Start, int End) Range(string value, int a, int b)
    {
        var boundaries = StringInfo.ParseCombiningCharacters(value).Append(value.Length).ToArray();
        return (boundaries.LastOrDefault(i => i <= Math.Min(a, b)), boundaries.FirstOrDefault(i => i >= Math.Max(a, b), value.Length));
    }

    public static TextLayer Replace(TextLayer layer, string value)
    {
        var old = layer.Content;
        if (layer.Runs.Length == 0 || old == value)
        {
            return layer with { Content = value };
        }
        var prefix = 0;
        while (prefix < Math.Min(old.Length, value.Length) && old[prefix] == value[prefix])
        {
            prefix++;
        }
        var suffix = 0;
        while (suffix < Math.Min(old.Length, value.Length) - prefix && old[^(suffix + 1)] == value[^(suffix + 1)])
        {
            suffix++;
        }
        var offset = value.Length - old.Length;
        List<TextStyleOverride> runs = [];
        foreach (var run in layer.Runs)
        {
            var start = run.Start < prefix ? run.Start : Math.Max(prefix, run.Start + offset);
            var end = run.End <= prefix ? run.End : Math.Max(prefix, run.End + offset);
            if (run.Start >= prefix && run.End <= old.Length - suffix || start >= end)
            {
                continue;
            }
            if (run.Start >= prefix)
            {
                start = Math.Max(value.Length - suffix, start);
            }
            (start, end) = Range(value, start, end);
            if (start < end)
            {
                runs.Add(run with { Start = start, End = end });
            }
        }
        return layer with { Content = value, Runs = [.. runs] };
    }
}
