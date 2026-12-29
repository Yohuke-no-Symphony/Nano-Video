using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal static class AssetRelations
{
    public static IEnumerable<Guid> Dependencies(ProjectDocument document, Guid id)
    {
        if (document.Graphs.FirstOrDefault(item => item.Id == id) is { } graph)
        {
            foreach (var node in graph.Graph.Nodes)
            {
                if (node.AssetId is { } asset)
                {
                    yield return asset;
                }
                if (node.GraphId is { } subgraph)
                {
                    yield return subgraph;
                }
                if (node.ScriptId is { } script)
                {
                    yield return script;
                }
            }
        }
        if (document.Timelines.FirstOrDefault(item => item.Id == id) is { } timeline)
        {
            if (timeline.Variant is { } variant)
            {
                yield return variant.SourceId;
            }
            var sequence = id == document.TimelineId ? document.Sequence : timeline.Sequence;
            foreach (var media in ProjectReferences.Media(sequence))
            {
                yield return media;
            }
            foreach (var effect in ProjectReferences.Effects(sequence))
            {
                yield return effect.GraphId;
            }
            foreach (var clip in sequence.Tracks.SelectMany(track => track.Clips))
            {
                if (clip.CompositionId is { } child)
                {
                    yield return child;
                }
            }
            if (id != document.TimelineId && timeline.MasterId is { } master)
            {
                yield return master;
            }
        }
        foreach (var dependency in ResourceReferences.Dependencies(document, id))
        {
            yield return dependency;
        }
        foreach (var dependency in ResourceReferences.DrawDependencies(document, id))
        {
            yield return dependency;
        }
    }

    public static void CheckRemoval(ProjectDocument old, ProjectDocument next)
    {
        var ids = old.Assets.Select(item => item.Id).Except(next.Assets.Select(item => item.Id))
            .Concat(old.Graphs.Select(item => item.Id).Except(next.Graphs.Select(item => item.Id)))
            .Concat(old.Scripts.Select(item => item.Id).Except(next.Scripts.Select(item => item.Id)))
            .Concat(old.Resources.Select(item => item.Id).Except(next.Resources.Select(item => item.Id)))
            .Concat(old.Timelines.Select(item => item.Id).Except(next.Timelines.Select(item => item.Id))).ToHashSet();
        if (ids.Count == 0)
        {
            return;
        }
        if (ids.Contains(old.TimelineId) || next.Timelines.Any(t => t.Variant is { } v && ids.Contains(v.SourceId)) ||
            ids.Any(id => ProjectReferences.UsesAsset(next, id) ||
            ProjectReferences.UsesGraph(next, id) || ResourceReferences.IsReferenced(next, id)) ||
            old.Resources.Where(item => item.Extension == ".hlsli").Select(item => item.Id)
                .Concat(old.Scripts.Where(item => item.Kind == "Shader").Select(item => item.Id))
                .Any(owner => !ids.Contains(owner) && ResourceReferences.Dependencies(old, owner).Any(ids.Contains)) ||
            ProjectReferences.Nodes(next).Any(node => ids.Contains(node.ScriptId ?? node.Id)) ||
            ProjectReferences.Sequences(next).SelectMany(s => s.Tracks).SelectMany(track => track.Clips)
                .Any(clip => clip.CompositionId is { } child && ids.Contains(child)))
        {
            throw new InvalidDataException(UiLanguage.Get("AssetInUse"));
        }
    }
}
