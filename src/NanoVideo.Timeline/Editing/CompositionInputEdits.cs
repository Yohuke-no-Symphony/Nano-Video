using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>Keep instance channels with their source while the clip hosts other content.</summary>
internal static class CompositionInputEdits
{
    internal static (Clip, TimelineBlackboard) Replace(Guid? previous, Clip clip, TimelineBlackboard board)
    {
        var saved = clip.SuspendedOverrides?.ToList() ?? [];
        var bindings = board.Bindings.ToList();
        var curves = clip.Curves.ToList();
        var drivers = new Dictionary<string, PropertyDriver[]>(clip.Drivers);
        var bakes = new Dictionary<string, PropertyBake[]>(clip.Bakes);
        var inputs = new Dictionary<Guid, BlackboardValue>(clip.BlackboardInputs);
        if (previous is { } source)
        {
            var keys = inputs.Keys.Select(TimelineBlackboard.Key)
                .Concat(curves.Select(c => c.Property)).Concat(drivers.Keys).Concat(bakes.Keys)
                .Concat(bindings.Where(b => b.Address.InstancePath.Length == 0 && b.Address.Target.ObjectId == clip.Id)
                    .Select(b => b.Address.Target.Property)).Distinct().ToArray();
            foreach (var key in keys)
            {
                if (!TimelineBlackboard.TryGetId(key, out var id))
                {
                    continue;
                }
                var address = new CompositionAddress(new(clip.Id, key));
                var parent = bindings.Find(b => b.Address == address);
                bindings.RemoveAll(b => b.Address == address);
                inputs.Remove(id, out var input);
                var curve = curves.Find(c => c.Property == key);
                curves.RemoveAll(c => c.Property == key);
                drivers.Remove(key, out var steps);
                bakes.Remove(key, out var baked);
                var edit = new CompositionOverride(new(new(id, key)))
                {
                    Value = input?.Value, AssetId = input?.AssetId, Text = input?.Text,
                    Keys = curve?.Keys, Drivers = steps
                };
                saved.Add(new(source, edit) { IsInput = true, ParentVariableId = parent?.VariableId, InputBakes = baked });
            }
        }
        foreach (var item in saved.Where(s => s.IsInput && s.CompositionId == clip.CompositionId).ToArray())
        {
            var edit = item.Edit;
            var key = edit.Address.Target.Property;
            if (!TimelineBlackboard.TryGetId(key, out var id))
            {
                continue;
            }
            if (edit.HasValue)
            {
                inputs.Add(id, new() { Value = edit.Value, AssetId = edit.AssetId, Text = edit.Text });
            }
            if (edit.Keys is { } keys)
            {
                curves.Add(new(key, keys));
            }
            if (edit.Drivers is { } steps)
            {
                drivers.Add(key, steps);
            }
            if (item.InputBakes is { } baked)
            {
                bakes.Add(key, baked);
            }
            if (item.ParentVariableId is { } variable && board.Variables.Any(v => v.Id == variable))
            {
                bindings.Add(new(variable, new(new(clip.Id, key))));
            }
            saved.Remove(item);
        }
        return (clip with
        {
            SuspendedOverrides = saved.Count == 0 ? null : [.. saved], BlackboardInputs = inputs,
            Curves = [.. curves], Drivers = drivers, Bakes = bakes
        }, board with { Bindings = [.. bindings] });
    }
}
