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

    public ProjectResource Resource(ProjectResource original, string path, bool rewriteSource = true)
    {
        Guid Remap(Guid id) => files.GetValueOrDefault(id, id);
        return original with
        {
            Id = Remap(original.Id), Path = path, Revision = null,
            Source = rewriteSource ? ResourceSource(original) : original.Source,
            ImportProfile = Profile(original.ImportProfile),
            SubAsset = RemapMember(original, path, Remap)
        };
    }

    internal static AssetMember? RemapMember(ProjectResource original, string path, Func<Guid, Guid> map) =>
        original.SubAsset is { } member ? new(map(member.ParentId), Path.GetFileName(path)) : null;

    public ImportProfile? Profile(ImportProfile? profile) => RemapProfile(profile, id => files.GetValueOrDefault(id, id));

    public string? Icon(string? icon) => RemapIcon(icon, id => files.GetValueOrDefault(id, id));

    internal static ImportProfile? RemapProfile(ImportProfile? profile, Func<Guid, Guid> map) => profile is null
        ? null : profile with { Settings = DataReferences.RewriteSettings(profile.Settings, map) };

    internal static string? RemapIcon(string? icon, Func<Guid, Guid> map) =>
        Guid.TryParse(icon, out var id) && id != Guid.Empty && map(id) is var replacement && replacement != id
            ? replacement.ToString() : icon;

    internal static string RemapSource(ProjectResource original, Func<Guid, Guid> map)
    {
        if (original.Extension is ".asmdef" or ".asmref")
        {
            var assembly = JsonNode.Parse(original.Source)!.AsObject();
            var changed = false;
            JsonNode?[] references = original.Extension == ".asmdef"
                ? assembly["references"]?.AsArray().ToArray() ?? [] : [assembly["reference"]];
            foreach (var reference in references)
            {
                if (reference is JsonValue item && item.TryGetValue<string>(out var value) &&
                    value.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(value[5..], out var id) &&
                    map(id) is var mapped && mapped != id)
                {
                    item.ReplaceWith($"GUID:{mapped:N}");
                    changed = true;
                }
            }
            return changed ? assembly.ToJsonString(new() { WriteIndented = true }) : original.Source;
        }
        if (original.Extension == ".nvasset" && !RigResources.IsMask(original))
        {
            return DataReferences.Rewrite(original.Source, map);
        }
        if (!RigResources.Recognizes(original) && original.Extension is not (".nvstyle" or ".nvmat"))
        {
            return original.Source;
        }
        // Preserve unknown fields. Treat GUID-shaped font names, keywords and other user input as ordinary data.
        var document = JsonNode.Parse(original.Source)!.AsObject();
        var root = (RigResources.IsMotion(original) || RigResources.IsMask(original)) && document.ContainsKey("TypeId")
            ? document["Data"] as JsonObject ?? throw new InvalidDataException(original.Path) : document;
        root["Id"] = map(original.Id);
        if (RigResources.Recognizes(original))
        {
            Remap(root["RigId"]);
            Remap(document["Icon"]);
            if (RigResources.IsAnimator(original))
            {
                foreach (var layer in root["Layers"]?.AsArray() ?? [])
                {
                    Remap(layer?["MaskId"]);
                    RemapStates(layer?["States"]);
                }
            }
            if (original.Extension == ".nvrig" && root["Slots"] is JsonArray slots)
            {
                foreach (var slot in slots)
                {
                    Remap(slot?["ImageId"]);
                    foreach (var image in slot?["Alternatives"]?.AsArray().ToArray() ?? [])
                    {
                        Remap(image);
                    }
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
        return document.ToJsonString(new() { WriteIndented = true });

        // Node, state and parameter GUIDs are local to the controller. Only motion entries target assets.
        void RemapStates(JsonNode? states)
        {
            foreach (var state in states?.AsArray() ?? [])
            {
                if (state?["SubMachine"] is { } machine)
                {
                    RemapStates(machine["States"]);
                }
                else if (state?["BlendTree"] is { } tree)
                {
                    RemapStates(tree["Children"]);
                }
                else
                {
                    Remap(state?["AnimationId"]);
                }
            }
        }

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
