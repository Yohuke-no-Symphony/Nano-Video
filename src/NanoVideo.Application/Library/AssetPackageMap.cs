using System.Text.Json.Nodes;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

// Register every copied timeline before projecting any of its parents or past versions.
internal sealed class AssetPackageMap
{
    private readonly Dictionary<Guid, Guid> files;
    private readonly Dictionary<Guid, Guid> locals = [];

    internal AssetPackageMap(IReadOnlyDictionary<Guid, Guid> files, IEnumerable<TimelineDocument> timelines)
    {
        this.files = new(files);
        HasCopies = files.Any(pair => pair.Key != pair.Value);
        foreach (var timeline in timelines)
        {
            Register(timeline);
        }
    }

    internal Dictionary<string, string> Versions { get; } = [];
    internal bool HasCopies { get; }
    internal Guid Id(Guid id) => files.GetValueOrDefault(id, id);
    private Guid Local(Guid id) => locals.GetValueOrDefault(id, id);

    private void Register(TimelineDocument timeline)
    {
        if (!HasCopies)
        {
            return;
        }
        var copy = Id(timeline.Id) != timeline.Id;
        foreach (var (id, replacement) in VariantProjection.Register(timeline))
        {
            locals.TryAdd(id, copy ? replacement : id);
        }
        SequenceCopy.Register(timeline.Sequence, locals, preserveIds: !copy);
        if (copy && timeline.Variant is { } variant)
        {
            // Deleted objects are absent from today's sequence but may still have recoverable changes.
            foreach (var id in variant.ObjectIds.Values)
            {
                locals.TryAdd(id, Guid.NewGuid());
            }
        }
    }

    internal TimelineDocument Timeline(TimelineDocument source, string path)
    {
        var timeline = source with
        {
            Id = Id(source.Id), Path = path, Name = Path.GetFileNameWithoutExtension(path)
        };
        if (HasCopies)
        {
            var projected = VariantProjection.Project(source, timeline, locals);
            var ids = VariantProjection.Register(projected).Keys.ToDictionary(key => key);
            var sequence = SequenceCopy.Duplicate(projected.Sequence, files, files, sources: ids,
                links: ids, preserveIds: true);
            timeline = timeline with
            {
                Sequence = sequence, MasterId = source.MasterId is { } master ? Id(master) : null
            };
        }
        if (source.Variant is { } variant)
        {
            timeline = timeline with
            {
                Variant = variant with
                {
                    SourceId = Id(variant.SourceId), BaseVersion = Versions[variant.BaseVersion],
                    ObjectIds = variant.ObjectIds.ToDictionary(pair => Local(pair.Key), pair => Local(pair.Value)),
                    Unmatched = variant.Unmatched.Select(RemapEdit).ToArray()
                }
            };
        }
        return timeline;
    }

    private VariantEdit RemapEdit(VariantEdit edit)
    {
        if (!HasCopies)
        {
            return edit;
        }
        // A recovery path contains stable array keys. Its two JSON fragments can be complete
        // records or individual values. Only GUID-typed members are references, never display text.
        var parts = edit.Path.Split('/');
        Type? type = typeof(TimelineDocument);
        for (var i = 0; i < parts.Length; i++)
        {
            var key = parts[i].Replace("~1", "/").Replace("~0", "~");
            var (member, guid) = Member(type, key);
            if (guid)
            {
                parts[i] = RemapKey(parts[i]);
            }
            type = member;
        }
        return edit with
        {
            Path = string.Join('/', parts), ObjectId = edit.ObjectId is { } owner ? Local(owner) : null,
            BaseVersion = Versions[edit.BaseVersion], Original = Rewrite(edit.Original), Local = Rewrite(edit.Local)
        };

        string Rewrite(string json) => Map(JsonNode.Parse(json), type)?.ToJsonString() ?? "null";

        string RemapKey(string key) => Guid.TryParse(key, out var id) && Id(Local(id)) is var mapped && mapped != id
            ? mapped.ToString(key.Length == 32 ? "N" : "D") : key;

        JsonNode? Map(JsonNode? node, Type? expected)
        {
            if (node is null || expected is null)
            {
                return node;
            }
            if (node is JsonValue && (expected == typeof(Guid) || expected == typeof(Guid?)))
            {
                return JsonValue.Create(RemapKey(node.ToString()));
            }
            if (node is JsonArray list)
            {
                var (element, _) = Member(expected, "");
                for (var i = 0; i < list.Count; i++)
                {
                    list[i] = Map(list[i], element);
                }
            }
            if (node is JsonObject item)
            {
                foreach (var (key, value) in item.ToArray())
                {
                    var (field, guid) = Member(expected, key);
                    item.Remove(key);
                    item[guid ? RemapKey(key) : key] = Map(value, field);
                }
            }
            return node;
        }

        static (Type? Type, bool GuidKey) Member(Type? container, string key)
        {
            if (container?.IsArray == true)
            {
                return (container.GetElementType(), true);
            }
            if (container?.IsGenericType == true && container.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                var arguments = container.GetGenericArguments();
                return (arguments[1], arguments[0] == typeof(Guid));
            }
            return (container?.GetProperty(key)?.PropertyType, false);
        }
    }

    internal ProjectDocument Baseline(ProjectDocument source)
    {
        foreach (var line in source.Timelines)
        {
            Register(line);
        }
        var copies = new ProjectSelectionCopy(source, files);
        var document = source with
        {
            Timelines = source.Timelines.Select(line => Timeline(line, line.Path)).ToArray(),
            Graphs = source.Graphs.Select(graph => files.ContainsKey(graph.Id) ?
                copies.Graph(graph, graph.Name, graph.Path) : graph).ToArray(),
            Assets = source.Assets.Select(item => item with { Id = Id(item.Id) }).ToArray(),
            Scripts = source.Scripts.Select(item => item with { Id = Id(item.Id) }).ToArray(),
            Resources = source.Resources.Select(item => item with
            {
                Id = Id(item.Id), Source = copies.ResourceSource(item)
            }).ToArray(),
            Subclips = source.Subclips.Select(item => item with
            {
                Selection = item.Selection with { AssetId = Id(item.Selection.AssetId) }
            }).ToArray(),
            TimelineFiles = source.TimelineFiles.Select(item => item with { Id = Id(item.Id) }).ToArray(),
            GraphFiles = source.GraphFiles.Select(item => item with { Id = Id(item.Id) }).ToArray()
        };
        return TimelineFiles.Activate(document, Id(source.TimelineId));
    }
}
