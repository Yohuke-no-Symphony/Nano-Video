using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal static class AssetRelations
{
    public static void CheckRemoval(ProjectDocument old, ProjectDocument next)
    {
        if (ResourceReferences.UsesAssetDirectory(old))
        {
            // Check scripts that still refer to removed or moved paths, allowing callers to be deleted in the same edit.
            var surviving = next.Scripts.ToDictionary(script => script.Id);
            foreach (var script in old.Scripts.Where(script => script.Kind != "Shader"))
            {
                if (surviving.TryGetValue(script.Id, out var current) && current.Source == script.Source &&
                    ResourceReferences.DrawDependencies(old, script.Id)
                        .Except(ResourceReferences.DrawDependencies(next, script.Id)).Any())
                {
                    throw new InvalidDataException(UiLanguage.Get("AssetInUse"));
                }
            }
        }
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
