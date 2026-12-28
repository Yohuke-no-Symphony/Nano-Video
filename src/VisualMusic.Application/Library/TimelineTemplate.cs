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
        var visual = SelectBranches(source.Sequence, track => track.Kind == TrackKind.Visual);
        var ids = ProjectReferences.LocalSources(new() { Tracks = visual }).Concat(source.Assets
            .Where(a => a.Kind is AssetKind.Image or AssetKind.Video).Select(a => a.Id)).ToHashSet();
        EffectInstance Unbind(EffectInstance effect) => effect with
        {
            Bindings = effect.Bindings.Where(pair => ids.Contains(pair.Value)).ToDictionary()
        };
        var sequence = new TimelineSequence
        {
            Tracks = visual.Select(track => track with
            {
                Effects = track.Effects.Select(Unbind).ToArray(),
                Transitions = track.Transitions.Select(t => t with { Effect = Unbind(t.Effect) }).ToArray(),
                Clips = track.Clips.Select(clip => clip with
                {
                    Effects = clip.Effects.Select(Unbind).ToArray(),
                    Generator = clip.Generator is { } generator ? Unbind(generator) : null
                }).ToArray()
            }).ToArray()
        };
        var used = ProjectReferences.Effects(sequence).Select(e => e.GraphId).ToHashSet();
        var references = source.Graphs.Where(g => used.Contains(g.Id))
            .Select(g => new VisualNode(Guid.NewGuid(), "Subgraph", g.Name, 0, 0) { GraphId = g.Id });
        var graphs = GraphReferences.Resolve(new([.. references], []), source.Graphs);
        NodeGraph Bind(NodeGraph graph) => graph with
        {
            Nodes = graph.Nodes.Select(node => node.Kind is "Audio" or "Midi" ? node with { AssetId = null } : node).ToArray()
        };
        return new(name, source.Width, source.Height, source.FrameRate)
        {
            Sequence = sequence,
            Graphs = graphs.Select(child => child with { Graph = Bind(child.Graph) }).ToArray(),
            Export = source.Export
        };
    }

    private static Track[] SelectBranches(TimelineSequence source, Func<Track, bool> include)
    {
        var selected = source.Tracks.Where(include).SelectMany(source.Hierarchy).Select(t => t.Id).ToHashSet();
        return source.Tracks.Where(t => selected.Contains(t.Id)).ToArray();
    }

    /// <summary>为当前工程新增并保存一条时间轴，返回以新时间轴为活动项的工程。</summary>
    public ProjectFile CreateTimeline(ProjectFile target, string folder = "Assets/Timelines")
    {
        var source = package.Document;
        var current = TimelineFiles.Prepare(target).Document;
        var name = AvailableName(target, current, folder);
        var timeline = TimelineFiles.Create(current, name, current.TimelineId, folder);
        var assetIds = source.Assets.ToDictionary(asset => asset.Id, _ => Guid.NewGuid());
        var definitions = new GroupInstantiation(source, assetIds);
        var visuals = definitions.CopyVisualTracks();
        var soundtrack = SelectBranches(timeline.Sequence, t => t.Kind is TrackKind.Audio or TrackKind.Midi);
        var next = definitions.Instantiate(timeline, target.DirectoryPath) with
        {
            Width = source.Width,
            Height = source.Height,
            FrameRate = source.FrameRate,
            Export = source.Export,
            Sequence = timeline.Sequence with { Tracks = [.. visuals, .. soundtrack] }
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
