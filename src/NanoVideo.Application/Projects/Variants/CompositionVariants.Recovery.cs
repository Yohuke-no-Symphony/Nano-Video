using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public static partial class CompositionVariants
{
    public static IReadOnlyDictionary<Guid, string> RecoveryTargets(TimelineDocument timeline, VariantEdit edit)
    {
        var parts = edit.Path.Split('/').Select(key => key.Replace("~1", "/").Replace("~0", "~")).ToArray();
        var targets = new Dictionary<Guid, string>();
        if (parts[0] != nameof(TimelineDocument.Sequence) || JsonNode.Parse(edit.Local) is not JsonObject record)
        {
            return targets;
        }
        var parent = JsonSerializer.SerializeToNode(timeline.Sequence);
        for (var i = 1; i < parts.Length - 1; i++)
        {
            parent = parent is JsonArray items ? Item(items, parts[i]) : (parent as JsonObject)?[parts[i]];
        }
        if (parent is JsonArray candidates)
        {
            foreach (var item in candidates.OfType<JsonObject>().Where(item => VariantMerge.Compatible(record, item)))
            {
                if (Guid.TryParse(item["Id"]?.ToString(), out var id))
                {
                    targets[id] = item["Name"]?.ToString() ?? item["Label"]?.ToString() ?? id.ToString("N")[..8];
                }
            }
        }
        return targets;
    }

    /// <summary>Restores saved local changes in place or transfers only edited fields to a compatible target.</summary>
    public static ProjectDocument Recover(ProjectDocument document, Guid variantId, Guid editId, Guid? targetId = null)
    {
        document = TimelineFiles.Capture(document);
        var current = Find(document, variantId);
        var lineage = current.Variant ?? throw Missing();
        var edit = lineage.Unmatched.SingleOrDefault(item => item.Id == editId) ?? throw Missing();
        var tree = JsonSerializer.SerializeToNode(current.Sequence)!;
        var parts = edit.Path.Split('/').Select(key => key.Replace("~1", "/").Replace("~0", "~")).ToArray();
        if (parts[0] != nameof(TimelineDocument.Sequence))
        {
            throw Missing();
        }
        var local = JsonNode.Parse(edit.Local) ?? throw Missing();
        var original = JsonNode.Parse(edit.Original);
        var parent = tree;
        for (var i = 1; i < parts.Length - 1; i++)
        {
            parent = (parent is JsonArray list ? Item(list, parts[i]) : parent[parts[i]]) ?? throw Missing();
        }
        var key = parts[^1];
        if (parts.Length == 1 && targetId is null)
        {
            tree = local;
        }
        else if (parent is JsonArray items && local is JsonObject record)
        {
            var target = Item(items, targetId?.ToString("N") ?? key);
            if (target is null && targetId is null)
            {
                var index = items.Count;
                if (parts[^2] == nameof(Track.Clips))
                {
                    var start = record[nameof(Clip.Start)]!.GetValue<double>();
                    index = items.TakeWhile(c => c![nameof(Clip.Start)]!.GetValue<double>() <= start).Count();
                }
                items.Insert(index, record);
            }
            else if (target is null || !VariantMerge.Compatible(record, target))
            {
                throw Missing();
            }
            else
            {
                var restored = ApplyDelta(original, record, target)!.AsObject();
                restored["Id"] = target["Id"]?.DeepClone();
                items[items.IndexOf(target)] = restored;
            }
        }
        else if (parent is JsonObject holder && targetId is null)
        {
            holder[key] = ApplyDelta(original, local, holder[key]);
        }
        else
        {
            throw Missing();
        }

        var recovered = current with
        {
            Sequence = tree.Deserialize<TimelineSequence>() ?? throw Missing(),
            Variant = lineage with { Unmatched = lineage.Unmatched.Where(item => item.Id != editId).ToArray() }
        };
        if (!VariantIntegrity.Valid(recovered, document))
        {
            throw new InvalidDataException(LanguageCatalog.Get("VariantUnresolved"));
        }
        return Replace(document, recovered);
    }

    private static JsonObject? Item(JsonArray items, string key) =>
        items.OfType<JsonObject>().SingleOrDefault(item => VariantMerge.ItemKey(item) == key);

    private static JsonNode? ApplyDelta(JsonNode? original, JsonNode? local, JsonNode? target)
    {
        if (JsonNode.DeepEquals(original, local))
        {
            return target?.DeepClone();
        }
        if (original is not JsonObject before || local is not JsonObject edited || target is not JsonObject current)
        {
            return local?.DeepClone();
        }
        var result = current.DeepClone().AsObject();
        foreach (var name in before.Select(item => item.Key).Union(edited.Select(item => item.Key)))
        {
            if (!edited.ContainsKey(name))
            {
                result.Remove(name);
            }
            else if (!JsonNode.DeepEquals(before[name], edited[name]))
            {
                result[name] = ApplyDelta(before[name], edited[name], current[name]);
            }
        }
        return result;
    }
}
