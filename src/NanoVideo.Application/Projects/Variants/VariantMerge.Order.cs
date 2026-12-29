using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal sealed partial class VariantMerge
{
    private static bool Keyed(JsonArray array, out Dictionary<string, JsonObject> lookup)
    {
        lookup = [];
        foreach (var node in array)
        {
            if (node is not JsonObject entry || ItemKey(entry) is not { } key || !lookup.TryAdd(key, entry))
            {
                return false;
            }
        }
        return true;
    }

    internal static string? ItemKey(JsonObject entry)
    {
        if (entry["Id"] is JsonValue id && id.TryGetValue<Guid>(out var guid))
        {
            return guid.ToString("N");
        }
        return entry["Property"]?.ToString() ?? entry["Time"]?.ToString();
    }

    private JsonNode MergeList(string path, string label, Guid? owner, Dictionary<string, JsonObject> original,
        Dictionary<string, JsonObject> local, Dictionary<string, JsonObject> source)
    {
        var items = new Dictionary<string, JsonNode>();
        foreach (var key in original.Keys.Union(source.Keys).Union(local.Keys))
        {
            var before = original.GetValueOrDefault(key);
            var here = local.GetValueOrDefault(key);
            var next = source.GetValueOrDefault(key);
            var caption = (here ?? next ?? before)!["Name"]?.ToString() ?? key;
            var id = Guid.TryParse(key, out var member) ? member : owner;
            Guid[] targets = [];
            if (before is not null && next is null && here is not null)
            {
                targets = source.Where(pair => !original.ContainsKey(pair.Key) && Compatible(before, pair.Value))
                    .Select(pair => pair.Value["Id"]?.GetValue<Guid>()).OfType<Guid>().ToArray();
            }
            var merged = Merge(Path(path, Escape(key)), Path(label, caption), id, before, here, next, targets);
            if (merged is not null)
            {
                items.Add(key, merged);
            }
        }

        var common = original.Keys.Where(k => source.ContainsKey(k) && local.ContainsKey(k)).ToHashSet();
        var prior = original.Keys.Where(common.Contains).ToArray();
        var left = local.Keys.Where(common.Contains).ToArray();
        var right = source.Keys.Where(common.Contains).ToArray();
        var useLocal = !prior.SequenceEqual(left);
        if (!prior.SequenceEqual(right))
        {
            var order = Path(path, "$order");
            if (useLocal && !left.SequenceEqual(right))
            {
                var choice = Decide(order, label, owner, VariantConflictKind.Order, JsonSerializer.SerializeToNode(prior),
                    JsonSerializer.SerializeToNode(left), JsonSerializer.SerializeToNode(right), []);
                useLocal = choice?.Choice != VariantChoice.Source;
            }
            else
            {
                changes[order] = new(order, label, owner, true, false)
                {
                    Base = JsonSerializer.Serialize(prior), Local = JsonSerializer.Serialize(left),
                    Source = JsonSerializer.Serialize(right)
                };
            }
        }
        var preferred = useLocal ? local : source;
        var secondary = useLocal ? source : local;
        var orderKeys = preferred.Keys.Where(items.ContainsKey).ToList();
        var alternate = secondary.Keys.Where(items.ContainsKey).ToArray();
        foreach (var key in alternate.Where(k => !preferred.ContainsKey(k)))
        {
            Place(orderKeys, alternate, key);
        }
        if (path == "Sequence/Tracks")
        {
            CheckPlacement(path, original, local, source, orderKeys);
        }
        IEnumerable<JsonNode> ordered = orderKeys.Select(key => items[key]);
        if (path.EndsWith("/Keys", StringComparison.Ordinal))
        {
            ordered = ordered.OrderBy(item => item["Time"]!.GetValue<double>());
        }
        else if (path.EndsWith("/Clips", StringComparison.Ordinal))
        {
            ordered = ordered.OrderBy(item => item["Start"]!.GetValue<double>());
        }
        return new JsonArray(ordered.ToArray());
    }

    private static void Place(List<string> order, string[] local, string key)
    {
        var index = Array.IndexOf(local, key);
        var prior = local.Take(index).LastOrDefault(order.Contains);
        var next = local.Skip(index + 1).FirstOrDefault(order.Contains);
        var insert = prior is not null ? order.IndexOf(prior) + 1 : next is not null ? order.IndexOf(next) : order.Count;
        order.Insert(insert, key);
    }

    private void CheckPlacement(string path, Dictionary<string, JsonObject> original, Dictionary<string, JsonObject> local,
        Dictionary<string, JsonObject> source, List<string> order)
    {
        var changedScope = ScopeChanged(original, source);
        var keys = local.Keys.ToArray();
        foreach (var key in keys.Where(k => !original.ContainsKey(k) && !source.ContainsKey(k)))
        {
            var index = Array.IndexOf(keys, key);
            var anchor = keys.Take(index).LastOrDefault(original.ContainsKey) ??
                keys.Skip(index + 1).FirstOrDefault(original.ContainsKey);
            var lost = anchor is not null && !source.ContainsKey(anchor);
            if (!lost && !changedScope)
            {
                continue;
            }
            var item = local[key];
            var current = Guid.Parse(key);
            var position = Path(Path(path, key), "$position");
            var targets = order.Where(k => k != key).Select(Guid.Parse).ToArray();
            var choice = Decide(position, item["Name"]?.ToString() ?? key, current,
                lost ? VariantConflictKind.Anchor : VariantConflictKind.RenderScope, original.GetValueOrDefault(anchor ?? ""),
                item, source.GetValueOrDefault(anchor ?? ""), targets);
            if (choice?.Choice == VariantChoice.Source)
            {
                Preserve(Path(path, key), current, null, item);
                order.Remove(key);
            }
            else if (choice?.Choice is VariantChoice.PlaceBefore or VariantChoice.PlaceAfter &&
                choice.TargetId is { } target && targets.Contains(target))
            {
                order.Remove(key);
                order.Insert(order.IndexOf(target.ToString("N")) + (choice.Choice == VariantChoice.PlaceAfter ? 1 : 0), key);
            }
        }
    }

    private static bool ScopeChanged(Dictionary<string, JsonObject> before, Dictionary<string, JsonObject> after)
    {
        static IEnumerable<JsonNode> Adjustments(JsonObject track) =>
            (track["Clips"]?.AsArray() ?? []).OfType<JsonNode>().Where(c => c["Kind"]!.GetValue<int>() == (int)ClipKind.Adjustment);
        static string[] Order(Dictionary<string, JsonObject> tracks) =>
            tracks.SelectMany(t => Adjustments(t.Value).Select(c => t.Key + "/" + c["Id"])).ToArray();
        if (!Order(before).SequenceEqual(Order(after)))
        {
            return true;
        }
        foreach (var (id, track) in before)
        {
            if (!after.TryGetValue(id, out var changed))
            {
                continue;
            }
            if (!JsonNode.DeepEquals(track["ParentId"], changed["ParentId"]) ||
                !JsonNode.DeepEquals(track["RenderQueue"], changed["RenderQueue"]) ||
                Adjustments(track).Any() && before.Keys.ToList().IndexOf(id) != after.Keys.ToList().IndexOf(id))
            {
                return true;
            }
            var clips = changed["Clips"]!.AsArray().OfType<JsonObject>().ToDictionary(c => c["Id"]!.GetValue<Guid>());
            foreach (var old in track["Clips"]!.AsArray().OfType<JsonObject>())
            {
                if (clips.TryGetValue(old["Id"]!.GetValue<Guid>(), out var next) &&
                    (new[] { "Mask", "QueueSourceId", "RenderQueue" }.Any(p => !JsonNode.DeepEquals(old[p], next[p])) ||
                     old["Kind"]!.GetValue<int>() == (int)ClipKind.Adjustment &&
                     new[] { "Start", "Duration" }.Any(p => !JsonNode.DeepEquals(old[p], next[p]))))
                {
                    return true;
                }
            }
        }
        return false;
    }
}
