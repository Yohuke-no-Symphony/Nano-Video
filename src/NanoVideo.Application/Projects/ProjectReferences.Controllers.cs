using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static partial class ProjectReferences
{
    /// <summary>查询指向活动合成控制器的显式绑定，含其他作品内的实例差异和暂时停用的绑定。</summary>
    public static IEnumerable<PropertyDriver> ControllerBindings(ProjectDocument document)
    {
        var sequence = document.Sequence;
        var local = Drivers(sequence).Concat(Components(sequence).SelectMany(component => component.Music.Values))
            .Concat(SuspendedGenerators(sequence).SelectMany(effect => effect.Drivers.Values).SelectMany(group => group));
        foreach (var driver in local.Where(driver => driver.ControllerId.HasValue))
        {
            yield return driver;
        }
        var definitions = document.Graphs.Where(graph => graph.Definition != null).ToDictionary(graph => graph.Id);
        foreach (var instance in Effects(sequence).Where(effect => definitions.ContainsKey(effect.GraphId)))
        {
            foreach (var driver in LayerControllers(definitions[instance.GraphId], instance))
            {
                yield return driver;
            }
        }
        // 变体会保留源对象 ID。逐级沿片段路径找到目标合成，不能只按控制器 ID 判断。
        var timelines = document.Timelines.ToDictionary(timeline => timeline.Id, timeline => timeline.Sequence);
        timelines[document.TimelineId] = sequence;
        var children = new Dictionary<Guid, Dictionary<Guid, Guid>>();
        foreach (var clip in timelines.Values.SelectMany(item => item.Tracks).SelectMany(track => track.Clips))
        {
            var bindings = clip.CompositionId is { } child
                ? clip.PropertyOverrides.Select(edit => (Source: child, Edit: edit)) : [];
            foreach (var (source, edit) in bindings.Concat((clip.SuspendedOverrides ?? [])
                .Select(item => (item.CompositionId, item.Edit))))
            {
                if (!edit.HasDrivers || !TargetsActive(source, edit.Address.InstancePath))
                {
                    continue;
                }
                var overrides = edit.Drivers ?? edit.EditedDrivers.Concat(edit.LocalDrivers);
                foreach (var driver in overrides.Where(driver => driver.ControllerId.HasValue))
                {
                    yield return driver;
                }
            }
        }

        bool TargetsActive(Guid id, Guid[] path)
        {
            foreach (var next in path)
            {
                if (!children.TryGetValue(id, out var index))
                {
                    if (!timelines.TryGetValue(id, out var current))
                    {
                        return false;
                    }
                    children[id] = index = current.Tracks.SelectMany(t => t.Clips)
                        .Where(c => c.Kind == ClipKind.Composition && c.CompositionId.HasValue)
                        .ToDictionary(c => c.Id, c => c.CompositionId!.Value);
                }
                if (!index.TryGetValue(next, out id))
                {
                    return false;
                }
            }
            return id == document.TimelineId;
        }
    }
}
