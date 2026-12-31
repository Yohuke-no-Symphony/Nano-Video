using System.Text.Json.Nodes;
using NanoVideo.Core.Graph;
using NanoVideo.Application.Library;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Duplicates timelines, graphs and resources in the same operation. Unselected project files remain shared.</summary>
public sealed class ProjectSelectionCopy
{
    private readonly Dictionary<Guid, Guid> files;
    private readonly Lazy<GroupInstantiation> definitions;
    private readonly Dictionary<Guid, Guid> objects = [];
    private readonly Dictionary<Guid, Guid> links = [];
    private readonly Dictionary<Guid, TimelineDocument> timelines;

    public ProjectSelectionCopy(ProjectDocument document, IReadOnlyDictionary<Guid, Guid> copies)
    {
        // Template export drops note-group assignments for excluded assets. Within a project, unselected media keep their original references.
        files = new(copies);
        definitions = new(() =>
        {
            var map = new Dictionary<Guid, Guid>(files);
            foreach (var id in document.Scripts.Select(item => item.Id).Concat(document.Graphs.Select(item => item.Id)))
            {
                map.TryAdd(id, id);
            }
            return new(document, map, map);
        });
        foreach (var asset in document.Assets)
        {
            files.TryAdd(asset.Id, asset.Id);
        }
        timelines = document.Timelines.Where(t => copies.ContainsKey(t.Id)).ToDictionary(t => t.Id);
        if (timelines.ContainsKey(document.TimelineId))
        {
            timelines[document.TimelineId] = TimelineFiles.Capture(document).Timelines.Single(t => t.Id == document.TimelineId);
        }
        // Register nested composition objects and drivers first so outer instances find the same copied property regardless of traversal order.
        foreach (var item in timelines.Values)
        {
            SequenceCopy.Register(item.Sequence, objects);
        }
    }

    public TimelineDocument Timeline(Guid original, string name, string path)
    {
        var timeline = timelines[original];
        return timeline with
        {
            Id = files[original], Name = name, Path = path, Variant = null,
            Sequence = SequenceCopy.Duplicate(timeline.Sequence, files, files, sources: objects, links: links)
        };
    }

    public GraphAsset Graph(GraphAsset original, string name, string path)
    {
        // Interface node IDs double as public port keys. Rewrite only project references and preserve labels, parameters and ports.
        var nodes = original.Graph.Nodes.Select(node => node with
        {
            AssetId = Map(node.AssetId), MaterialId = Map(node.MaterialId),
            ScriptId = Map(node.ScriptId), GraphId = Map(node.GraphId),
            GroupScheme = node.GroupScheme?.RemapAssets(files),
            Ports = [.. node.Ports], Settings = new(node.Settings)
        }).ToArray();
        return original with
        {
            Id = files[original.Id], Name = name, Path = path, Definition = original.Definition is null ? null : definitions.Value.CloneDefinition(original),
            Graph = new(nodes, [.. original.Graph.Connections])
        };
    }

    public string ResourceSource(ProjectResource original) => RemapSource(original, id => files.GetValueOrDefault(id, id));

    internal static string RemapSource(ProjectResource original, Func<Guid, Guid> map)
    {
        if (!RigResources.Recognizes(original.Extension) && original.Extension is not (".nvstyle" or ".nvmat"))
        {
            return original.Source;
        }
        // Preserve unknown fields. Treat GUID-shaped font names, keywords and other user input as ordinary data.
        var root = JsonNode.Parse(original.Source)!.AsObject();
        root["Id"] = map(original.Id);
        if (RigResources.Recognizes(original.Extension))
        {
            Remap(root["RigId"]);
            foreach (var slot in root["Slots"]?.AsArray() ?? [])
            {
                Remap(slot?["ImageId"]);
                foreach (var image in slot?["Alternatives"]?.AsArray().ToArray() ?? [])
                {
                    Remap(image);
                }
            }
        }
        else if (original.Extension == ".nvstyle")
        {
            Remap(root["Style"]?["FontAssetId"]);
        }
        else
        {
            Remap(root["ShaderId"]);
            if (root["Passes"] is JsonArray passes)
            {
                foreach (var pass in passes)
                {
                    Remap(pass?["ShaderId"]);
                }
            }
            if (root["Textures"] is JsonObject textures)
            {
                foreach (var value in textures.Select(p => p.Value).ToArray())
                {
                    Remap(value);
                }
            }
        }
        return root.ToJsonString(new() { WriteIndented = true });

        void Remap(JsonNode? node)
        {
            if (node is JsonValue value && Guid.TryParse(value.ToString(), out var id) && map(id) is var mapped && id != mapped)
            {
                value.ReplaceWith(mapped);
            }
        }
    }

    private Guid? Map(Guid? id) => id.HasValue ? files.GetValueOrDefault(id.Value, id.Value) : null;
}
