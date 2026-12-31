using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static partial class CompositionResources
{
    private static (TimelineSequence Inner, TimelineSequence Outer) ExtractBindings(
        TimelineSequence inner, TimelineSequence outer, Guid instance)
    {
        var board = outer.Blackboard;
        if (board.Bindings.Length == 0)
        {
            return (inner, outer);
        }
        var owners = Ids(inner);
        var moved = board.Bindings.Where(b => owners.Contains(
            b.Address.InstancePath.FirstOrDefault(b.Address.Target.ObjectId))).ToArray();
        if (moved.Length == 0)
        {
            return (inner, outer);
        }
        // Preserve shared controls by exposing one new child input for each distinct parent variable.
        var used = moved.Select(binding => binding.VariableId).ToHashSet();
        var inputs = board.Variables.Where(v => used.Contains(v.Id))
            .ToDictionary(v => v.Id, v => v with { Id = Guid.NewGuid(), IsPublic = true, Choices = [.. v.Choices] });
        var child = new TimelineBlackboard
        {
            Variables = [.. inputs.Values],
            Bindings = moved.Select(b => b with { VariableId = inputs[b.VariableId].Id }).ToArray()
        };
        var forwarded = inputs.Select(pair => new TimelineVariableBinding(pair.Key,
            new(new(instance, TimelineBlackboard.Key(pair.Value.Id)))));
        var parent = board with { Bindings = [.. board.Bindings.Except(moved), .. forwarded] };
        return (inner with { Blackboard = child }, outer with { Blackboard = parent });
    }

    private static TimelineSequence RemapInputs(TimelineSequence sequence, Guid instance,
        TimelineBlackboard original, TimelineBlackboard copy)
    {
        if (original.Variables.Length == 0)
        {
            return sequence;
        }
        // SequenceCopy preserves declaration order. Restrict the new IDs to this instance and its readers.
        var ids = original.Variables.Zip(copy.Variables).ToDictionary(pair => pair.First.Id, pair => pair.Second.Id);
        string Key(string key) => TimelineBlackboard.RemapKey(key, ids);
        PropertyReference Reference(PropertyReference reference) => reference.ObjectId == instance
            ? reference with { Property = Key(reference.Property) } : reference;
        CompositionAddress Address(CompositionAddress address) => address with { Target = Reference(address.Target) };
        Dictionary<string, PropertyDriver[]> Drivers(Dictionary<string, PropertyDriver[]> drivers, bool owner = false) =>
            owner || drivers.Values.Any(list => list.Any(d => d.Source?.ObjectId == instance))
                ? PropertyDriver.Remap(drivers, preserveIds: true, propertyKey: owner ? Key : null, mapSource: Reference)
                : drivers;
        EffectInstance Effect(EffectInstance effect) => effect with { Drivers = Drivers(effect.Drivers) };
        Clip ClipInputs(Clip clip)
        {
            var owner = clip.Id == instance;
            clip = clip with
            {
                Drivers = Drivers(clip.Drivers, owner),
                Generator = clip.Generator is { } generator ? Effect(generator) : null,
                Effects = clip.Effects.Select(Effect).ToArray()
            };
            return !owner ? clip : clip with
            {
                BlackboardInputs = clip.BlackboardInputs.ToDictionary(p => ids.GetValueOrDefault(p.Key, p.Key), p => p.Value),
                Curves = clip.Curves.Select(c => c with { Property = Key(c.Property) }).ToArray(),
                Bakes = PropertyBake.Copy(clip.Bakes, Key)
            };
        }
        return sequence with
        {
            Blackboard = sequence.Blackboard with
            {
                Bindings = sequence.Blackboard.Bindings.Select(b => b with { Address = Address(b.Address) }).ToArray()
            },
            Parameters = sequence.Parameters.Select(p => p with { Address = Address(p.Address) }).ToArray(),
            Tracks = sequence.Tracks.Select(t => t with
            {
                Drivers = Drivers(t.Drivers), Clips = t.Clips.Select(ClipInputs).ToArray(),
                Effects = t.Effects.Select(Effect).ToArray(),
                Transitions = t.Transitions.Select(c => c with { Effect = Effect(c.Effect) }).ToArray()
            }).ToArray()
        };
    }
}
