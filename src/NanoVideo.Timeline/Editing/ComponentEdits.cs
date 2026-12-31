using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

public static class ComponentEdits
{
    public static TimelineSequence Change(TimelineSequence sequence, Guid owner, Guid id,
        Func<ScriptComponent, ScriptComponent> edit)
    {
        return Edit(sequence, owner, list =>
        {
            var current = list.FirstOrDefault(c => c.Id == id) ?? throw Missing();
            var next = edit(current);
            if (next.ScriptId != current.ScriptId || next.Id != current.Id)
            {
                throw Missing();
            }
            return list.Select(item => item.Id == id ? next : item).ToArray();
        });
    }

    public static TimelineSequence Attach(TimelineSequence sequence, Guid owner, ScriptComponent component)
    {
        if (component.Id == Guid.Empty || component.ScriptId == Guid.Empty ||
            ComponentLifecycle.IsUsed(sequence, component.Id))
        {
            throw Missing();
        }
        return Edit(sequence, owner, list => [.. list, component]);
    }

    /// <summary>Switches sources after the caller checks the new script's ports. Preserves component identity and all instance data.</summary>
    public static TimelineSequence RebindScript(TimelineSequence sequence, Guid owner, Guid componentId,
        Guid currentScriptId, Guid scriptId)
    {
        return Edit(sequence, owner, list =>
        {
            var current = list.FirstOrDefault(c => c.Id == componentId && c.ScriptId == currentScriptId);
            if (current is null || scriptId == Guid.Empty)
            {
                throw Missing();
            }
            return list.Select(c => c.Id == componentId ? c with { ScriptId = scriptId } : c).ToArray();
        });
    }

    public static TimelineSequence Remove(TimelineSequence sequence, Guid owner, Guid id)
    {
        EnsureUnused(sequence, id);
        var changed = Edit(sequence, owner, list => list.Any(c => c.Id == id)
            ? list.Where(c => c.Id != id).ToArray() : throw Missing());
        return changed with { Blackboard = changed.Blackboard.WithoutOwners(new HashSet<Guid> { id }) };
    }

    internal static IEnumerable<PropertyDriver> References(TimelineSequence sequence, Guid id) =>
        sequence.Tracks.SelectMany(track => track.Drivers.Values
                .Concat(track.Clips.SelectMany(clip => clip.Drivers.Values))
                .Concat(TimelineProperties.Instances(track).Where(effect => effect.Id != id).SelectMany(effect => effect.Drivers.Values)))
            .SelectMany(group => group).Where(driver => driver.ControllerId == id || driver.Source?.ObjectId == id);

    public static void EnsureUnused(TimelineSequence sequence, Guid id)
    {
        var references = References(sequence, id).Count();
        if (references > 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Format("ComponentUsed", references));
        }
    }

    public static TimelineSequence Reorder(TimelineSequence sequence, Guid owner, Guid id, Guid destination)
    {
        return Edit(sequence, owner, list =>
        {
            var source = Array.FindIndex(list, item => item.Id == id);
            var target = Array.FindIndex(list, item => item.Id == destination);
            if (source < 0 || target < 0)
            {
                throw Missing();
            }
            if (source == target)
            {
                return list;
            }
            var items = list.ToList();
            items.RemoveAt(source);
            items.Insert(target, list[source]);
            return [.. items];
        });
    }

    public static ScriptComponent SetParameter(ScriptComponent component, string port, PropertyValue value, VideoTime? time)
    {
        if (!value.IsValid)
        {
            throw new InvalidDataException(LanguageCatalog.Format("ComponentInvalid", port));
        }
        if (!time.HasValue)
        {
            var parameters = new Dictionary<string, PropertyValue>(component.Parameters) { [port] = value };
            return component with { Parameters = parameters };
        }
        if (!NumericLayout.For(value.Count).CanAnimate)
        {
            throw new InvalidDataException(LanguageCatalog.Format("ComponentInvalid", port));
        }
        return component with { Curves = TimelineProperties.SetNumericKey(component.Curves, port, time.Value, value) };
    }

    private static TimelineSequence Edit(TimelineSequence sequence, Guid owner, Func<ScriptComponent[], ScriptComponent[]> edit) =>
        sequence.Tracks.Any(track => track.Id == owner)
            ? TimelineProperties.ChangeTrack(sequence, owner, track => track with { Components = edit(track.Components) })
            : TimelineProperties.ChangeClip(sequence, owner, clip => clip with { Components = edit(clip.Components) });

    private static InvalidOperationException Missing() => new(LanguageCatalog.Get("ScriptComponentMissing"));
}
