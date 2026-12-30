using System.Text.Json.Nodes;
using NanoVideo.Core.Graph;
using NanoVideo.Application.Library;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>为同一次复制的时间线、图和资源生成副本。未选中的工程文件继续共享。</summary>
public sealed class ProjectSelectionCopy
{
    private readonly Dictionary<Guid, Guid> files;
    private readonly Lazy<GroupInstantiation> definitions;
    private readonly Dictionary<Guid, Guid> objects = [];
    private readonly Dictionary<Guid, Guid> links = [];
    private readonly Dictionary<Guid, TimelineDocument> timelines;

    public ProjectSelectionCopy(ProjectDocument document, IReadOnlyDictionary<Guid, Guid> copies)
    {
        // 音符分组在导出模板时会去掉未打包的分配。工程内的未选媒体则保持原引用。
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
        // 先登记子合成内部的对象和驱动。无论文件遍历顺序如何，外层实例都能指向副本中的同一属性。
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
            Id = files[original], Name = name, Path = path, Variant = null, MasterId = Map(timeline.MasterId),
            Sequence = SequenceCopy.Duplicate(timeline.Sequence, files, files, sources: objects, links: links)
        };
    }

    public GraphAsset Graph(GraphAsset original, string name, string path)
    {
        // 图内的接口节点 ID 同时是公开端口键。只改工程引用，标签、参数和端口保持原意。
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
        if (original.Extension is not (".nvstyle" or ".nvmat"))
        {
            return original.Source;
        }
        // 保留尚未识别的字段，尤其不要把恰好形似 GUID 的字体名、关键字等用户输入当作引用。
        var root = JsonNode.Parse(original.Source)!.AsObject();
        root["Id"] = map(original.Id);
        if (original.Extension == ".nvstyle")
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
