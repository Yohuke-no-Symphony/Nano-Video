using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed class VariantTree
{
    private readonly Dictionary<Guid, string> names = [];
    private readonly Dictionary<Guid, string> icons = [];
    private readonly Dictionary<Guid, VariantTreeNode> groups = [];

    internal VariantTree(CompositionUpdate update, IReadOnlyDictionary<string, (VariantConflict Conflict, VariantResolution Choice)> decisions)
    {
        var document = update.Preview;
        foreach (var item in document.Resources)
        {
            Register(item.Id, item.Name, "File");
        }
        foreach (var item in document.Assets)
        {
            Register(item.Id, item.Name, "File");
        }
        foreach (var item in document.Graphs)
        {
            Register(item.Id, item.Name, "Effect");
        }
        foreach (var item in document.Scripts)
        {
            Register(item.Id, item.Label, "Code");
        }
        foreach (var item in document.Timelines)
        {
            Register(item.Id, item.Name, "Timeline");
        }
        if (update.Incoming is { } source)
        {
            Index(source.Sequence);
        }
        Index(update.Current.Sequence);
        var root = new VariantTreeNode(update.Current.Name, "Timeline");
        Roots = [root];
        var conflicts = update.Conflicts.ToDictionary(c => c.Id);
        var changes = update.Changes.ToList();
        foreach (var missing in update.Conflicts.Where(c => c.Kind == VariantConflictKind.MissingSource))
        {
            changes.Add(new(missing.Id, missing.Path, missing.ObjectId, false, true));
        }
        foreach (var change in changes.OrderByDescending(change => change.Conflict))
        {
            var conflict = conflicts.GetValueOrDefault(change.Id);
            var saved = decisions.GetValueOrDefault(change.Id);
            var detail = conflict ?? saved.Conflict;
            var parent = root;
            var parts = change.Id.Split('/');
            var labels = new List<string>();
            foreach (var part in parts.Take(parts.Length - 1))
            {
                if (!Guid.TryParse(part, out var id) || !names.TryGetValue(id, out var name))
                {
                    continue;
                }
                if (!groups.TryGetValue(id, out var group))
                {
                    group = new(name, icons[id]);
                    parent.Children.Add(group);
                    groups[id] = group;
                }
                parent = group;
                labels.Add(name);
            }
            var title = Caption(parts);
            labels.Add(title);
            var status = conflict is not null ? ConflictTitle(conflict.Kind) : change.Automatic ?
                UiLanguage.Get("VariantAutomatic") : ResolutionTitle(saved.Choice);
            var node = new VariantTreeNode(title, conflict is not null ? "Warning" : change.Automatic ? "Link" : "Check")
            {
                Path = string.Join("  /  ", labels),
                Change = change, Conflict = conflict, Status = status,
                Base = Value(detail?.Base ?? change.Base, parts[^1]),
                Local = Value(detail?.Local ?? change.Local, parts[^1]),
                Source = Value(detail?.Source ?? change.Source, parts[^1])
            };
            parent.Children.Add(node);
            Leaves.Add(node);
        }
    }

    public VariantTreeNode[] Roots { get; }
    internal List<VariantTreeNode> Leaves { get; } = [];

    internal VariantTarget Target(Guid id) => new(id, names.GetValueOrDefault(id, id.ToString("N")[..8]));

    private void Register(Guid id, string name, string icon)
    {
        names[id] = name;
        icons[id] = icon;
    }

    private void Index(TimelineSequence sequence)
    {
        foreach (var track in sequence.Tracks)
        {
            Register(track.Id, track.Name, "Layers");
            foreach (var clip in track.Clips)
            {
                Register(clip.Id, clip.Name, clip.Kind switch
                {
                    ClipKind.Text => "TextLayer", ClipKind.Shape => "ShapeLayer",
                    ClipKind.Composition => "Timeline", ClipKind.Adjustment => "AdjustmentLayer", _ => "Video"
                });
            }
        }
        foreach (var item in ProjectReferences.Components(sequence))
        {
            Register(item.Id, Target(item.ScriptId).Name, "Code");
        }
        foreach (var item in ProjectReferences.Effects(sequence))
        {
            Register(item.Id, Target(item.Material?.MaterialId ?? item.GraphId).Name, "Effect");
        }
        foreach (var item in sequence.Controllers)
        {
            Register(item.Id, item.Name, "Headphones");
        }
        foreach (var item in sequence.Parameters)
        {
            Register(item.Id, item.Name, "Link");
        }
        foreach (var item in sequence.Markers)
        {
            Register(item.Id, item.Name, "Marker");
        }
    }

    private string Caption(string[] parts)
    {
        var key = parts[^1].Replace("~1", "/").Replace("~0", "~");
        if (Guid.TryParse(key, out var id))
        {
            return Target(id).Name;
        }
        if (parts.Length > 1 && parts[^2] == "Box" && key is "Width" or "Height")
        {
            return UiLanguage.Get("LayerContent" + key);
        }
        if (key is "X" or "Y" && parts.Length > 1)
        {
            return $"{Label(parts[^2])} {key}";
        }
        return Label(key);
    }

    private static string Label(string key)
    {
        var known = key switch
        {
            "Version" => "AboutVersion", "Source" => "VariantSource", "References" => "VariantReference",
            "Name" => "SequenceName", "Content" => "LayerContent", "Fill" or "Color" => "StyleColor",
            "GradientEnd" => "LayerGradient", "Enabled" => "SequenceEnable", "Start" => "SequenceStart",
            "Duration" => "SequenceDuration", "RenderQueue" => "MaterialQueue", "Transform" => "SequenceTransform",
            "Shape" => "LayerShape", "Text" => "LayerText", "Curves" or "Keys" => "CompositionAnimation",
            "Parameters" => "CompositionParameters", "$position" => "ChannelPosition", "$order" => "VariantOrder",
            _ => null
        };
        if (known is not null)
        {
            return UiLanguage.Get(known);
        }
        foreach (var prefix in new[] { "Channel", "Layer", "Style", "Sequence", "Port", "" })
        {
            var translated = UiLanguage.Get(prefix + key);
            if (translated != prefix + key && !translated.Contains('{'))
            {
                return translated;
            }
        }
        return key;
    }

    private static string ConflictTitle(VariantConflictKind kind) =>
        UiLanguage.Get(kind == VariantConflictKind.MissingSource ? "VariantMissing" : "Variant" + kind);

    private string ResolutionTitle(VariantResolution? resolution)
    {
        var label = UiLanguage.Get(resolution?.Choice switch
        {
            VariantChoice.Local => "VariantKeep", VariantChoice.Source => "VariantAccept", VariantChoice.Rebind => "VariantRebind",
            VariantChoice.PlaceBefore => "VariantBeforeTarget", VariantChoice.PlaceAfter => "VariantAfterTarget", _ => "VariantResolved"
        });
        return resolution?.TargetId is { } target ? $"{label} · {Target(target).Name}" : label;
    }

    private string Value(string? json, string field)
    {
        if (json is null)
        {
            return UiLanguage.Get("VariantDeleted");
        }
        if (field is "Version" or "Source")
        {
            return json;
        }
        using var value = JsonDocument.Parse(json);
        return Display(value.RootElement, field);
    }

    private string Display(JsonElement item, string field)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            var text = item.GetString()!;
            return Guid.TryParse(text, out var id) ? Target(id).Name : text;
        }
        if (item.ValueKind == JsonValueKind.Array)
        {
            return string.Join(" · ", item.EnumerateArray().Select(entry => Display(entry, field)));
        }
        if (item.ValueKind == JsonValueKind.Object)
        {
            if (item.TryGetProperty("Name", out var name))
            {
                return name.ToString();
            }
            if (item.TryGetProperty("Id", out var id) && id.TryGetGuid(out var guid))
            {
                return Target(guid).Name;
            }
            if (item.TryGetProperty("Tracks", out var tracks))
            {
                return Display(tracks, field);
            }
            return string.Join("   ", item.EnumerateObject().Where(pair => pair.Value.ValueKind is not JsonValueKind.Null)
                .Select(pair => $"{Label(pair.Name)} {Display(pair.Value, pair.Name)}"));
        }
        if (field is "Fill" or "Color" or "Stroke" or "GradientEnd" && item.TryGetUInt32(out var color))
        {
            return $"#{color:X8}";
        }
        return item.ValueKind == JsonValueKind.Null ? UiLanguage.Get("VariantNoValue") : item.ToString();
    }
}
