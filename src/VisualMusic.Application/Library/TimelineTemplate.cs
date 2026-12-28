using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Library;

/// <summary>模板保存时选中的画面及其独立依赖。套用时沿用目标时间轴的曲目和选段。</summary>
public sealed class TimelineTemplate
{
    private readonly ProjectFile package;

    internal TimelineTemplate(ProjectFile package)
    {
        this.package = package;
    }

    public bool HasCode => package.Document.Scripts.Length > 0;

    internal static ProjectDocument SelectVisuals(string name, ProjectDocument source)
    {
        var main = source.Graph ?? new NodeGraph([], []);
        var children = GraphReferences.Resolve(main, source.Graphs);
        var nodes = main.Nodes.Concat(children.SelectMany(child => child.Graph.Nodes));
        var automatic = nodes.Any(node => node is { Kind: "Image", AssetId: null });
        var images = source.Assets.Where(asset => asset.Kind == AssetKind.Image).Select(asset => asset.Id).ToArray();
        var first = images.Length > 0 ? images[0] : (Guid?)null;
        var scenes = source.Scenes;
        if (automatic && first.HasValue)
        {
            scenes = scenes.Select((scene, index) => scene with
            {
                ImageId = scene.ImageId ?? (index < images.Length ? images[index] : first)
            }).ToArray();
        }

        NodeGraph Bind(NodeGraph graph) => graph with
        {
            Nodes = graph.Nodes.Select(node => node.Kind switch
            {
                "Audio" or "Midi" => node with { AssetId = null },
                "Image" when scenes.Length == 0 && node.AssetId is null => node with { AssetId = first },
                _ => node
            }).ToArray()
        };

        return new(name, source.Width, source.Height, source.FrameRate)
        {
            Graph = Bind(main),
            Graphs = children.Select(child => child with { Graph = Bind(child.Graph) }).ToArray(),
            Export = source.Export,
            Scenes = scenes
        };
    }

    /// <summary>为当前工程新增并保存一条时间轴，返回以新时间轴为活动项的工程。</summary>
    public ProjectFile CreateTimeline(ProjectFile target, string folder = "Assets/Timelines")
    {
        var source = package.Document;
        var current = TimelineFiles.Prepare(target).Document;
        var name = AvailableName(target, current, folder);
        var timeline = TimelineFiles.Create(current, name, current.TimelineId, folder);
        var assetIds = source.Assets.ToDictionary(asset => asset.Id, _ => Guid.NewGuid());
        var next = new GroupInstantiation(source, assetIds).Instantiate(timeline, target.DirectoryPath) with
        {
            Width = source.Width,
            Height = source.Height,
            FrameRate = source.FrameRate,
            Export = source.Export,
            Scenes = source.Scenes.Select(scene => scene with
            {
                Id = Guid.NewGuid(),
                ImageId = scene.ImageId is { } id ? assetIds[id] : null
            }).ToArray()
        };
        var file = target with { Document = next };
        _ = TimelineFiles.PrepareSave(file);
        var copies = LibraryCatalog.CopyDependencies(package, file, assetIds);
        try
        {
            return ProjectStore.Persist(file with { Document = next with { Assets = [.. next.Assets, .. copies] } });
        }
        catch
        {
            foreach (var copy in copies)
            {
                File.Delete(AssetCatalog.Resolve(file, copy));
            }
            throw;
        }
    }

    private string AvailableName(ProjectFile file, ProjectDocument document, string folder)
    {
        var names = document.Timelines.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = package.Document.Name;
        for (var suffix = 2; ; suffix++)
        {
            var path = TimelineFiles.RelativeName(folder, name, ".vmtimeline");
            if (!names.Contains(name) && !Path.Exists(TimelineFiles.Resolve(file.DirectoryPath, path, "Timelines", ".vmtimeline")))
            {
                return name;
            }
            name = $"{package.Document.Name} {suffix}";
        }
    }
}
