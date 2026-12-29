using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

internal sealed partial class VariantMerge(VariantInput input, IReadOnlyDictionary<string, VariantResolution> decisions)
{
    private readonly Dictionary<string, VariantChange> changes = [];
    private readonly Dictionary<string, VariantConflict> conflicts = [];
    private readonly List<VariantEdit> unmatched = [.. input.Current.Variant!.Unmatched];
    private readonly HashSet<Guid> referenced = ReferencedObjects(input.Document, input.Current.Id);

    internal CompositionUpdate Build()
    {
        var current = input.Current;
        var lineage = current.Variant!;
        if (input.Source is null)
        {
            var missing = new VariantConflict("Source", current.Name, lineage.SourceId, VariantConflictKind.MissingSource,
                input.Baseline.Name, current.Name, null, []);
            return new(input, current, [], [missing], decisions);
        }
        var ids = new Dictionary<Guid, Guid>(input.Ids);
        foreach (var (path, choice) in decisions.Where(d => d.Value.Choice == VariantChoice.Rebind))
        {
            if (!Guid.TryParse(path.Split('/')[^1], out var previous) || choice.TargetId is not { } target ||
                !ids.ContainsValue(target))
            {
                throw new InvalidDataException(LanguageCatalog.Get("VariantStale"));
            }
            // Keep the variant ID so that upstream instances continue to address it.
            var from = ids.Single(pair => pair.Value == previous).Key;
            var to = ids.Single(pair => pair.Value == target).Key;
            ids.Remove(from);
            ids[to] = previous;
            changes[path] = new(path, path, previous, false, false);
        }
        var baseline = VariantProjection.Project(input.Baseline, current, input.Ids);
        var source = VariantProjection.Project(input.Source, current, ids);
        var local = current with { Variant = null };
        var result = Merge("", "", null, JsonSerializer.SerializeToNode(baseline), JsonSerializer.SerializeToNode(local),
            JsonSerializer.SerializeToNode(source));
        var candidate = result!.Deserialize<TimelineDocument>()!;
        var valid = VariantIntegrity.Valid(candidate, input.Document);
        if (!valid && conflicts.Count != 0)
        {
            // An unplaced or deleted layer can temporarily overlap its replacement.
            // Wait for that decision before reporting a separate reference conflict.
            candidate = local;
        }
        else if (!valid)
        {
            var resolution = Decide("Sequence/References", current.Name, current.Id, VariantConflictKind.Reference,
                JsonSerializer.SerializeToNode(baseline.Sequence), JsonSerializer.SerializeToNode(local.Sequence),
                JsonSerializer.SerializeToNode(source.Sequence), []);
            if (resolution?.Choice == VariantChoice.Source)
            {
                Preserve("Sequence", current.Id, JsonSerializer.SerializeToNode(baseline.Sequence),
                    JsonSerializer.SerializeToNode(local.Sequence)!);
            }
            candidate = resolution?.Choice == VariantChoice.Source ? source : local;
        }
        if (changes.Count == 0 && input.SourceVersion != lineage.BaseVersion)
        {
            changes["Version"] = new("Version", input.Source.Name, input.Source.Id, true, false)
            {
                Base = lineage.BaseVersion, Local = lineage.BaseVersion, Source = input.SourceVersion
            };
        }
        candidate = candidate with
        {
            Variant = lineage with { BaseVersion = input.SourceVersion, ObjectIds = ids, Unmatched = [.. unmatched] }
        };
        return new(input, candidate, [.. changes.Values], [.. conflicts.Values], decisions, source);
    }

    private JsonNode? Merge(string path, string label, Guid? owner, JsonNode? original, JsonNode? local, JsonNode? source,
        Guid[]? targets = null)
    {
        if (JsonNode.DeepEquals(original, source))
        {
            return local?.DeepClone();
        }
        var unchanged = JsonNode.DeepEquals(original, local);
        var bound = owner is { } id && referenced.Contains(id) ||
            source is null && referenced.Count > 0 && ContainsReference(original);
        if (original is JsonObject a && local is JsonObject b && source is JsonObject c)
        {
            if ((!unchanged || bound) && !Compatible(a, c))
            {
                return ResolveValue(path, label, owner, VariantConflictKind.Type, original, local, source, targets);
            }
            var result = new JsonObject();
            foreach (var key in a.Select(p => p.Key).Union(b.Select(p => p.Key)).Union(c.Select(p => p.Key)))
            {
                var member = Path(path, Escape(key));
                var value = Merge(member, Path(label, key), owner, a[key], b[key], c[key]);
                if (value is not null || b.ContainsKey(key) && c.ContainsKey(key))
                {
                    result[key] = value;
                }
            }
            return result;
        }
        if (original is JsonArray old && local is JsonArray here && source is JsonArray next &&
            Keyed(old, out var previous) && Keyed(here, out var current) && Keyed(next, out var updated))
        {
            return MergeList(path, label, owner, previous, current, updated);
        }
        if ((unchanged && !(source is null && bound && original is JsonObject)) || JsonNode.DeepEquals(source, local))
        {
            changes[path] = new(path, label, owner, true, false)
            {
                Base = original?.ToJsonString(), Local = local?.ToJsonString(), Source = source?.ToJsonString()
            };
            return source?.DeepClone();
        }
        var kind = source is null || local is null ? VariantConflictKind.Removed : VariantConflictKind.Field;
        return ResolveValue(path, label, owner, kind, original, local, source, targets);
    }

    private JsonNode? ResolveValue(string path, string label, Guid? owner, VariantConflictKind kind,
        JsonNode? original, JsonNode? local, JsonNode? source, Guid[]? targets)
    {
        var choice = Decide(path, label, owner, kind, original, local, source, targets ?? []);
        if (choice?.Choice != VariantChoice.Source)
        {
            return local?.DeepClone();
        }
        if (local is not null && kind is VariantConflictKind.Removed or VariantConflictKind.Type)
        {
            Preserve(path, owner, original, local);
        }
        return source?.DeepClone();
    }

    private void Preserve(string path, Guid? owner, JsonNode? original, JsonNode local)
    {
        unmatched.Add(new(Guid.NewGuid(), path, owner, input.Current.Variant!.BaseVersion,
            original?.ToJsonString() ?? "null", local.ToJsonString()));
    }

    private VariantResolution? Decide(string path, string label, Guid? owner, VariantConflictKind kind,
        JsonNode? original, JsonNode? local, JsonNode? source, Guid[] targets)
    {
        var resolution = decisions.GetValueOrDefault(path);
        if (resolution is null)
        {
            conflicts[path] = new(path, label, owner, kind, original?.ToJsonString(), local?.ToJsonString(),
                source?.ToJsonString(), targets);
        }
        changes[path] = new(path, label, owner, false, resolution is null)
        {
            Base = original?.ToJsonString(), Local = local?.ToJsonString(), Source = source?.ToJsonString()
        };
        return resolution;
    }

    private static HashSet<Guid> ReferencedObjects(ProjectDocument document, Guid variant)
    {
        var ids = new HashSet<Guid>();
        foreach (var clip in document.Timelines.SelectMany(t => t.Sequence.Tracks).SelectMany(t => t.Clips)
            .Where(c => c.CompositionId == variant))
        {
            ids.UnionWith(clip.ImageOverrides.Keys);
            ids.UnionWith(clip.TextOverrides.Keys);
            foreach (var edit in clip.PropertyOverrides)
            {
                ids.Add(edit.Address.InstancePath.Length > 0 ? edit.Address.InstancePath[0] : edit.Address.Target.ObjectId);
            }
        }
        return ids;
    }

    private bool ContainsReference(JsonNode? node) => node switch
    {
        JsonObject obj => obj["Id"] is JsonValue id && id.TryGetValue<Guid>(out var value) && referenced.Contains(value)
            || obj.Any(child => ContainsReference(child.Value)),
        JsonArray array => array.Any(ContainsReference),
        _ => false
    };

    internal static bool Compatible(JsonObject previous, JsonObject source) =>
        new[] { "Kind", "GraphId", "MaterialId", "ScriptId" }.All(key => JsonNode.DeepEquals(previous[key], source[key]));

    private static string Escape(string name) => name.Replace("~", "~0").Replace("/", "~1");
    private static string Path(string parent, string item) => parent.Length == 0 ? item : $"{parent}/{item}";
}
