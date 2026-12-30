using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Movable cards for clips and tracks. The inspector keeps the transform first.</summary>
public static class ComponentOrder
{
    public static ComponentOrderKey[] List(Track track, Clip? clip) =>
        List(track, clip, clip is null ? null : track.Transitions.FirstOrDefault(item => item.RightId == clip.Id));

    // Anchor new items after structural edits so removing adjacent items in the same group cannot change their insertion point.
    internal static bool StructureChanged(EffectInstance[] before, EffectInstance[] after,
        ScriptComponent[] scripts, ScriptComponent[] updated)
    {
        if (before.Length != after.Length || scripts.Length != updated.Length)
        {
            return true;
        }
        if (before != after)
        {
            for (var i = 0; i < before.Length; i++)
            {
                if (before[i].Id != after[i].Id || before[i].Local != after[i].Local)
                {
                    return true;
                }
            }
        }
        if (scripts != updated)
        {
            for (var i = 0; i < scripts.Length; i++)
            {
                if (scripts[i].Id != updated[i].Id)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static IEnumerable<EffectInstance> Effects(Track track, Clip? clip, Transition? incoming)
    {
        var effects = clip?.Effects ?? track.Effects;
        if ((clip is null ? track.InspectorOrder : clip.InspectorOrder) is not { Length: > 0 })
        {
            if (incoming is not null)
            {
                yield return incoming.Effect;
            }
            for (var i = effects.Length - 1; i >= 0; i--)
            {
                yield return effects[i];
            }
            if (clip?.Generator is { } generator)
            {
                yield return generator;
            }
            yield break;
        }

        var byId = effects.ToDictionary(item => item.Id);
        if (incoming is not null)
        {
            byId.Add(incoming.Effect.Id, incoming.Effect);
        }
        if (clip?.Generator is { } source)
        {
            byId.Add(source.Id, source);
        }
        foreach (var key in List(track, clip, incoming))
        {
            if (key.Slot == "Effect")
            {
                yield return byId[key.Id];
            }
        }
    }

    private static ComponentOrderKey[] List(Track track, Clip? clip, Transition? incoming)
    {
        var effects = clip?.Effects ?? track.Effects;
        var scripts = clip?.Components ?? track.Components;
        var saved = clip is null ? track.InspectorOrder : clip.InspectorOrder;
        var defaults = new List<ComponentOrderKey>(effects.Length + scripts.Length + 4);
        if (clip is not null)
        {
            defaults.Add(new("Content", clip.Id));
            if (clip.Mask is not null)
            {
                defaults.Add(new("Mask", clip.Id));
            }
        }
        if (incoming is not null)
        {
            defaults.Add(new("Effect", incoming.Effect.Id));
        }
        for (var i = effects.Length - 1; i >= 0; i--)
        {
            defaults.Add(new("Effect", effects[i].Id));
        }
        if (clip?.Generator is { } generator)
        {
            defaults.Add(new("Effect", generator.Id));
        }
        defaults.AddRange(scripts.Select(item => new ComponentOrderKey("Script", item.Id)));
        if (saved is not { Length: > 0 })
        {
            return [.. defaults];
        }

        // Ignore removed components and duplicate keys. Cuts and generators are for display only and belong to no effect group.
        var missing = defaults.ToHashSet();
        var order = saved.Where(missing.Remove).ToList();
        if (clip is not null)
        {
            var content = new ComponentOrderKey("Content", clip.Id);
            if (missing.Contains(content))
            {
                order.Insert(0, content);
            }
            var mask = new ComponentOrderKey("Mask", clip.Id);
            if (missing.Contains(mask))
            {
                order.Insert(order.IndexOf(content) + 1, mask);
            }
        }
        var firstEffect = order.FindIndex(key => key.Slot is "Effect" or "Script");
        if (firstEffect < 0)
        {
            firstEffect = order.Count;
        }
        if (incoming is not null && missing.Contains(new("Effect", incoming.Effect.Id)))
        {
            order.Insert(firstEffect++, new("Effect", incoming.Effect.Id));
        }
        foreach (var group in effects.GroupBy(item => item.Stage))
        {
            Project(group.Reverse().Select(item => new ComponentOrderKey("Effect", item.Id)).ToArray(), true);
        }
        if (clip?.Generator is { } added && missing.Contains(new("Effect", added.Id)))
        {
            var position = order.FindLastIndex(key => key.Slot == "Effect");
            order.Insert(position < 0 ? firstEffect : position + 1, new("Effect", added.Id));
        }
        Project(scripts.Select(item => new ComponentOrderKey("Script", item.Id)).ToArray(), false);
        return [.. order];

        // Saved keys control how groups interleave. Use the actual arrays after MCP sorting, space changes and linked updates.
        void Project(ComponentOrderKey[] group, bool prepend)
        {
            if (group.Length == 0)
            {
                return;
            }
            var members = group.ToHashSet();
            var fresh = group.Where(missing.Contains).ToArray();
            if (fresh.Length > 0)
            {
                var position = prepend ? order.FindIndex(members.Contains) : order.Count;
                order.InsertRange(position < 0 ? firstEffect : position, fresh);
            }
            var index = 0;
            for (var i = 0; i < order.Count; i++)
            {
                if (members.Contains(order[i]))
                {
                    order[i] = group[index++];
                }
            }
        }
    }

    public static TimelineSequence Move(TimelineSequence sequence, Guid host, ComponentOrderKey sourceKey,
        ComponentOrderKey targetKey, bool after)
    {
        var track = sequence.Tracks.FirstOrDefault(t => t.Id == host || t.Clips.Any(c => c.Id == host))
            ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));
        var clip = track.Clips.FirstOrDefault(c => c.Id == host);
        var order = List(track, clip).ToList();
        var from = order.IndexOf(sourceKey);
        var to = order.IndexOf(targetKey);
        if (from < 0 || to < 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ComponentConflict"));
        }
        to += (after ? 1 : 0) - (from < to ? 1 : 0);
        if (sourceKey == targetKey || from == to)
        {
            return sequence;
        }
        order.RemoveAt(from);
        order.Insert(to, sourceKey);

        var effects = clip?.Effects ?? track.Effects;
        var scripts = clip?.Components ?? track.Components;
        if (sourceKey.Slot == "Effect" && effects.FirstOrDefault(item => item.Id == sourceKey.Id) is { } moved)
        {
            // Reorder only array positions occupied by this stage to preserve evaluation order across stages.
            var peers = effects.Where(item => item.Stage == moved.Stage).ToDictionary(item => item.Id);
            var queue = new Queue<EffectInstance>(order.AsEnumerable().Reverse()
                .Where(key => key.Slot == "Effect" && peers.ContainsKey(key.Id)).Select(key => peers[key.Id]));
            if (!queue.SequenceEqual(effects.Where(item => item.Stage == moved.Stage)))
            {
                effects = effects.Select(item => item.Stage == moved.Stage ? queue.Dequeue() : item).ToArray();
            }
        }
        else if (sourceKey.Slot == "Script")
        {
            var peers = scripts.ToDictionary(item => item.Id);
            var sorted = order.Where(key => key.Slot == "Script").Select(key => peers[key.Id]).ToArray();
            if (!scripts.SequenceEqual(sorted))
            {
                scripts = sorted;
            }
        }
        if (clip is null)
        {
            var result = TimelineProperties.ChangeTrack(sequence, host, current => current with
            {
                InspectorOrder = [.. order], Effects = effects, Components = scripts
            });
            ComponentLifecycle.OnValidate(sequence, null, track.Effects, effects, result);
            return result;
        }
        return TimelineProperties.ChangeClip(sequence, host, current => current with
        {
            InspectorOrder = [.. order], Effects = effects, Components = scripts
        });
    }
}
