using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Creates an evaluation copy. Original curves, driver stacks and baked intervals remain in the editor document.</summary>
public static class BlackboardResolver
{
    public static ProjectDocument Apply(ProjectDocument source, IReadOnlyDictionary<Guid, BlackboardValue>? inputs = null)
    {
        var board = source.Sequence.Blackboard;
        if (board.Variables.Length == 0)
        {
            return source;
        }
        if (inputs is { Count: > 0 })
        {
            board = board with
            {
                Variables = board.Variables.Select(v =>
                {
                    if (!v.IsPublic || !inputs.TryGetValue(v.Id, out var value))
                    {
                        return v;
                    }
                    if (!v.Accepts(value))
                    {
                        throw TimelineBlackboardEditor.Invalid();
                    }
                    return v with { DefaultValue = value };
                }).ToArray()
            };
            source = source with { Sequence = source.Sequence with { Blackboard = board } };
        }
        if (board.Bindings.Length == 0)
        {
            return source;
        }
        var byId = board.Variables.ToDictionary(v => v.Id);
        var edits = new List<CompositionOverride>();
        foreach (var binding in board.Bindings)
        {
            if (!byId.TryGetValue(binding.VariableId, out var variable))
            {
                throw TimelineBlackboardEditor.Invalid();
            }
            var input = variable.DefaultValue;
            if (input.AssetId is null && variable.Kind is BlackboardKind.Asset or BlackboardKind.Font)
            {
                continue;
            }
            if (binding.Rgba && input.Value is { Count: 1 } number)
            {
                var bits = (uint)number.X;
                input = input with { Value = new((bits >> 16 & 255) / 255d, (bits >> 8 & 255) / 255d,
                    (bits & 255) / 255d, (bits >> 24) / 255d) };
            }
            edits.Add(new(binding.Address)
            {
                Id = variable.Id, Value = input.Value, Text = input.Text,
                AssetId = variable.Kind == BlackboardKind.Asset ? input.AssetId : null,
                FontAssetId = variable.Kind == BlackboardKind.Font ? input.AssetId : null,
                Keys = [], Drivers = []
            });
        }
        var direct = edits.Where(e => e.Address.InstancePath.Length == 0).ToLookup(e => e.Address.Target.ObjectId);
        var document = CompositionProperties.Resolve(source, [.. edits]);
        Dictionary<string, PropertyBake[]> Bakes(Guid id, Dictionary<string, PropertyBake[]> bakes)
        {
            if (bakes.Count == 0 || !direct.Contains(id))
            {
                return bakes;
            }
            var updated = new Dictionary<string, PropertyBake[]>(bakes);
            foreach (var edit in direct[id])
            {
                updated.Remove(edit.Address.Target.Property);
            }
            return updated;
        }
        ScriptComponent Script(ScriptComponent component)
        {
            foreach (var edit in direct[component.Id])
            {
                var key = edit.Address.Target.Property;
                var variable = byId[edit.Id];
                if (variable.Kind is BlackboardKind.String or BlackboardKind.Boolean or BlackboardKind.Enum)
                {
                    var text = variable.Kind switch
                    {
                        BlackboardKind.Boolean => edit.Value!.Value.X == 0 ? "false" : "true",
                        BlackboardKind.Enum => variable.Choices[(int)edit.Value!.Value.X],
                        _ => edit.Text!
                    };
                    var fields = component.Fields?.Copy() ?? new();
                    fields.Values[key] = new(variable.Kind.ToString(), text);
                    component = component with { Fields = fields };
                }
                else if ((edit.AssetId ?? edit.FontAssetId) is { } resource)
                {
                    component = component with { Objects = new(component.Objects) { [key] = resource } };
                }
                else if (edit.Value is { } number)
                {
                    var music = new Dictionary<string, PropertyDriver>(component.Music);
                    music.Remove(key);
                    component = component with
                    {
                        Parameters = new(component.Parameters) { [key] = number },
                        Curves = component.Curves.Where(c => c.Property != key).ToArray(), Music = music
                    };
                }
            }
            return component;
        }
        EffectInstance Effect(EffectInstance effect) => effect with { Bakes = Bakes(effect.Id, effect.Bakes) };
        var tracks = document.Sequence.Tracks.Select(track => track with
        {
            Bakes = Bakes(track.Id, track.Bakes), Components = track.Components.Select(Script).ToArray(),
            Effects = track.Effects.Select(Effect).ToArray(),
            Transitions = track.Transitions.Select(t => t with { Effect = Effect(t.Effect) }).ToArray(),
            Clips = track.Clips.Select(clip => clip with
            {
                Components = clip.Components.Select(Script).ToArray(), Bakes = Bakes(clip.Id, clip.Bakes),
                Effects = clip.Effects.Select(Effect).ToArray(),
                Generator = clip.Generator is { } effect ? Effect(effect) : null
            }).ToArray()
        }).ToArray();
        return document with { Sequence = document.Sequence with { Tracks = tracks } };
    }
}
