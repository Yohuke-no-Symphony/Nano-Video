using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Edits definitions on the active timeline and values on individual composition clips.</summary>
public static class TimelineBlackboardEditor
{
    public static TimelineVariable Create(CompositionField field, string name)
    {
        var kind = Kind(field);
        var number = field.Value;
        if (kind == BlackboardKind.Color && number is { Count: 4 } color)
        {
            static uint Byte(double n) => (uint)Math.Round(Math.Clamp(n, 0, 1) * 255);
            number = new PropertyValue((Byte(color.W) << 24) | (Byte(color.X) << 16) | (Byte(color.Y) << 8) | Byte(color.Z));
        }
        return new(Guid.NewGuid(), name.Trim(), kind, new()
        {
            Value = number, Text = field.Text, AssetId = field.AssetId
        })
        {
            Choices = field.Choices, AssetKind = field.AssetKind
        };
    }

    private static BlackboardKind Kind(CompositionField field)
    {
        if (field.Variable is { } input)
        {
            return input.Kind;
        }
        if (field.ProjectFont)
        {
            return BlackboardKind.Font;
        }
        if (field.AssetKind.HasValue)
        {
            return BlackboardKind.Asset;
        }
        if (field.Text is not null)
        {
            return BlackboardKind.String;
        }
        if (field.Toggle)
        {
            return BlackboardKind.Boolean;
        }
        if (field.Choices.Length > 0)
        {
            return BlackboardKind.Enum;
        }
        if (field.Color || field.Layout == NumericLayout.Color)
        {
            return BlackboardKind.Color;
        }
        return field.Value?.Count switch
        {
            2 => BlackboardKind.Vector2,
            3 => BlackboardKind.Vector3,
            4 => BlackboardKind.Vector4,
            _ => BlackboardKind.Number
        };
    }

    public static bool Compatible(TimelineVariable variable, CompositionField field) =>
        variable.Kind == Kind(field) && (variable.Kind != BlackboardKind.Enum || variable.Choices.SequenceEqual(field.Choices)) &&
        (variable.Kind != BlackboardKind.Asset || variable.AssetKind is { } kind && field.Accepts(kind));

    public static CompositionField[] InputFields(ProjectDocument document, Clip clip)
    {
        if (clip.CompositionId is not { } id || document.Timelines.FirstOrDefault(t => t.Id == id) is not { } child)
        {
            return [];
        }
        return child.Sequence.Blackboard.Variables.Where(v => v.IsPublic).Select(variable =>
        {
            var key = TimelineBlackboard.Key(variable.Id);
            var value = clip.BlackboardInputs.GetValueOrDefault(variable.Id, variable.DefaultValue);
            return new CompositionField(new(new(clip.Id, key)), clip.Name)
            {
                Variable = variable, Label = variable.Name, Choices = variable.Choices, Value = value.Value,
                Text = value.Text, AssetId = value.AssetId, AssetKind = variable.AssetKind,
                ProjectFont = variable.Kind == BlackboardKind.Font, Toggle = variable.Kind == BlackboardKind.Boolean,
                Color = variable.Kind == BlackboardKind.Color,
                Drivable = variable.Numeric && (variable.Kind != BlackboardKind.Number ||
                    !OnlyVolume(document, child, variable.Id, [])),
                Animatable = variable.Numeric && variable.Kind != BlackboardKind.Vector4,
                Drivers = clip.Drivers.GetValueOrDefault(key, []),
                Keys = clip.Curves.FirstOrDefault(c => c.Property == key)?.Keys ?? []
            };
        }).ToArray();
    }

    // The sample mixer supports envelopes but does not execute frame drivers.
    private static bool OnlyVolume(ProjectDocument document, TimelineDocument timeline, Guid id, HashSet<Guid> path)
    {
        if (!path.Add(timeline.Id))
        {
            return false;
        }
        var found = false;
        foreach (var binding in timeline.Sequence.Blackboard.Bindings.Where(b => b.VariableId == id))
        {
            found = true;
            var current = timeline;
            foreach (var step in binding.Address.InstancePath)
            {
                if (Child(current, step) is not { } nested)
                {
                    return false;
                }
                current = nested;
            }
            var target = binding.Address.Target;
            if (target.Property == nameof(Clip.Volume) &&
                current.Sequence.Tracks.Any(t => t.Id == target.ObjectId || t.Clips.Any(c => c.Id == target.ObjectId)))
            {
                continue;
            }
            if (!TimelineBlackboard.TryGetId(target.Property, out var input) ||
                Child(current, target.ObjectId) is not { } next || !OnlyVolume(document, next, input, path))
            {
                return false;
            }
        }
        path.Remove(timeline.Id);
        return found;

        TimelineDocument? Child(TimelineDocument owner, Guid clipId)
        {
            var childId = owner.Sequence.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == clipId)?.CompositionId;
            return document.Timelines.FirstOrDefault(t => t.Id == childId);
        }
    }

    public static TimelineSequence Add(ProjectDocument document, TimelineVariable variable)
    {
        var board = document.Sequence.Blackboard;
        if (board.Variables.Any(v => v.Id == variable.Id))
        {
            throw Invalid();
        }
        Check(document, variable);
        return document.Sequence with { Blackboard = board with { Variables = [.. board.Variables, variable] } };
    }

    public static TimelineSequence Update(ProjectDocument document, TimelineVariable variable, int? index = null)
    {
        var board = document.Sequence.Blackboard;
        var list = board.Variables.ToList();
        var prior = list.FindIndex(v => v.Id == variable.Id);
        if (prior < 0 || index < 0 || index >= list.Count)
        {
            throw Invalid();
        }
        var old = list[prior];
        if (variable.Choices is null || old.Kind != variable.Kind || old.AssetKind != variable.AssetKind || !old.Choices.SequenceEqual(variable.Choices))
        {
            RequireUnused(document, variable.Id);
        }
        else if (old.IsPublic && !variable.IsPublic)
        {
            RequireUnused(document, variable.Id, externalOnly: true);
        }
        Check(document, variable);
        list.RemoveAt(prior);
        list.Insert(index ?? prior, variable);
        return document.Sequence with { Blackboard = board with { Variables = [.. list] } };
    }

    public static TimelineSequence Remove(ProjectDocument document, Guid id)
    {
        var board = document.Sequence.Blackboard;
        if (!board.Variables.Any(v => v.Id == id))
        {
            throw Invalid();
        }
        RequireUnused(document, id);
        return document.Sequence with { Blackboard = board with { Variables = board.Variables.Where(v => v.Id != id).ToArray() } };
    }

    public static TimelineSequence Bind(ProjectDocument document, Guid variableId, CompositionAddress address,
        CompositionField? field = null)
    {
        var board = document.Sequence.Blackboard;
        var variable = board.Variables.FirstOrDefault(v => v.Id == variableId) ?? throw Invalid();
        RequireUnlocked(document.Sequence, address);
        field ??= CompositionProperties.Fields(document, filter: [address]).FirstOrDefault();
        if (field is null || field.Address != address || !Compatible(variable, field) ||
            variable.Kind is BlackboardKind.Asset or BlackboardKind.Font && variable.DefaultValue.AssetId is null)
        {
            throw Invalid();
        }
        var binding = new TimelineVariableBinding(variableId, address)
        {
            Rgba = variable.Kind == BlackboardKind.Color && field.Value?.Count == 4
        };
        return document.Sequence with
        {
            Blackboard = board with { Bindings = [.. board.Bindings.Where(b => b.Address != address), binding] }
        };
    }

    public static TimelineSequence Unbind(ProjectDocument document, CompositionAddress address)
    {
        RequireUnlocked(document.Sequence, address);
        var board = document.Sequence.Blackboard;
        return document.Sequence with
        {
            Blackboard = board with { Bindings = board.Bindings.Where(b => b.Address != address).ToArray() }
        };
    }

    public static TimelineSequence SetInput(ProjectDocument document, Guid clipId, Guid variableId, BlackboardValue? value)
    {
        var sequence = document.Sequence;
        var target = new PropertyReference(clipId, TimelineBlackboard.Key(variableId));
        RequireUnlocked(sequence, new(target));
        var clip = sequence.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == clipId) ?? throw Invalid();
        var variable = InputFields(document, clip).FirstOrDefault(f => f.Variable?.Id == variableId)?.Variable;
        if (variable is null || sequence.Blackboard.Bound(target) is not null)
        {
            throw Invalid();
        }
        var inputs = new Dictionary<Guid, BlackboardValue>(clip.BlackboardInputs);
        if (value is null)
        {
            inputs.Remove(variableId);
        }
        else
        {
            CheckValue(document, variable, value);
            inputs[variableId] = value;
        }
        return sequence with
        {
            Tracks = sequence.Tracks.Select(t => !t.Clips.Contains(clip) ? t : t with
            {
                Clips = t.Clips.Select(c => c.Id == clipId ? c with { BlackboardInputs = inputs } : c).ToArray()
            }).ToArray()
        };
    }

    public static bool HasInputOverrides(TimelineSequence sequence, Clip clip) =>
        clip.BlackboardInputs.Count > 0 || clip.Curves.Any(curve => IsInputKey(curve.Property)) ||
        clip.Drivers.Keys.Any(IsInputKey) || clip.Bakes.Keys.Any(IsInputKey) ||
        sequence.Blackboard.Bindings.Any(binding => IsInputBinding(binding, clip.Id));

    public static TimelineSequence ResetInputs(ProjectDocument document, Guid clipId)
    {
        var sequence = document.Sequence;
        var track = sequence.Tracks.FirstOrDefault(t => t.Clips.Any(c => c.Id == clipId)) ?? throw Invalid();
        var clip = track.Clips.First(c => c.Id == clipId);
        if (clip.Kind != ClipKind.Composition)
        {
            throw Invalid();
        }
        RequireUnlocked(sequence, new(new(clipId, nameof(Clip.BlackboardInputs))));
        if (!HasInputOverrides(sequence, clip))
        {
            return sequence;
        }
        var reset = clip with
        {
            BlackboardInputs = [],
            Curves = clip.Curves.Where(curve => !IsInputKey(curve.Property)).ToArray(),
            Drivers = clip.Drivers.Where(pair => !IsInputKey(pair.Key)).ToDictionary(),
            Bakes = clip.Bakes.Where(pair => !IsInputKey(pair.Key)).ToDictionary()
        };
        var board = sequence.Blackboard;
        return sequence with
        {
            Blackboard = board with { Bindings = board.Bindings.Where(b => !IsInputBinding(b, clipId)).ToArray() },
            Tracks = sequence.Tracks.Select(t => t != track ? t : t with
            {
                Clips = t.Clips.Select(c => c.Id == clipId ? reset : c).ToArray()
            }).ToArray()
        };
    }

    private static bool IsInputKey(string property) => TimelineBlackboard.TryGetId(property, out _);

    private static bool IsInputBinding(TimelineVariableBinding binding, Guid clipId) =>
        binding.Address.InstancePath.Length == 0 && binding.Address.Target.ObjectId == clipId &&
        IsInputKey(binding.Address.Target.Property);

    private static void RequireUnlocked(TimelineSequence sequence, CompositionAddress address)
    {
        var id = address.InstancePath.Length > 0 ? address.InstancePath[0] : address.Target.ObjectId;
        var track = sequence.Tracks.FirstOrDefault(t => t.Id == id || t.Clips.Any(c => c.Id == id || c.Generator?.Id == id ||
            c.Components.Any(p => p.Id == id) || c.Effects.Any(e => e.Id == id)) || t.Effects.Any(e => e.Id == id) ||
            t.Components.Any(c => c.Id == id) || t.Transitions.Any(c => c.Effect.Id == id));
        if (track is not null && sequence.Hierarchy(track).Any(t => t.Locked))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceTrackLocked"));
        }
    }

    public static IEnumerable<(Track Track, Clip Clip, SuspendedRig? Saved, Guid ParameterId)> RigUses(
        TimelineSequence sequence, Guid variableId)
    {
        foreach (var track in sequence.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                foreach (var input in clip.Rig?.Parameters ?? [])
                {
                    if (input.Source == RigParameterSource.Blackboard && input.SourceId == variableId)
                    {
                        yield return (track, clip, null, input.ParameterId);
                    }
                }
                foreach (var saved in clip.SuspendedRigs ?? [])
                {
                    foreach (var input in saved.Instance.Parameters)
                    {
                        if (input.Source == RigParameterSource.Blackboard && input.SourceId == variableId)
                        {
                            yield return (track, clip, saved, input.ParameterId);
                        }
                    }
                }
            }
        }
    }

    private static void RequireUnused(ProjectDocument document, Guid id, bool externalOnly = false)
    {
        var key = TimelineBlackboard.Key(id);
        if (!externalOnly && (document.Sequence.Blackboard.Bindings.Any(b => b.VariableId == id) ||
            RigUses(document.Sequence, id).Any()) ||
            ProjectReferences.Sequences(document).Any(s =>
                s.Tracks.SelectMany(t => t.Clips).Any(c => c.CompositionId == document.TimelineId &&
                    (c.BlackboardInputs.ContainsKey(id) || c.Curves.Any(k => k.Property == key) || c.Drivers.ContainsKey(key) ||
                     c.Bakes.ContainsKey(key)) || c.PropertyOverrides.Any(o => o.Address.Target.Property == key) ||
                    c.SuspendedOverrides?.Any(o => o.IsInput && (o.ParentVariableId == id ||
                        o.CompositionId == document.TimelineId && o.Edit.Address.Target.Property == key)) == true) ||
                s.Blackboard.Bindings.Any(b => b.Address.Target.Property == key) ||
                s.Parameters.Any(p => p.Address.Target.Property == key) ||
                ProjectReferences.Drivers(s).Any(d => d.Source?.Property == key)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("TimelineVariableInUse"));
        }
    }

    internal static void Validate(TimelineSequence sequence)
    {
        var board = sequence.Blackboard;
        if (board?.Variables is null || board.Bindings is null || board.Variables.Any(v => v is null || !ValidDefinition(v)) ||
            board.Variables.DistinctBy(v => v.Id).Count() != board.Variables.Length ||
            board.Variables.DistinctBy(v => v.Name.Trim(), StringComparer.OrdinalIgnoreCase).Count() != board.Variables.Length ||
            board.Bindings.Any(b => b?.Address is null || !board.Variables.Any(v =>
                v.Id == b.VariableId && (!b.Rgba || v.Kind == BlackboardKind.Color))) ||
            board.Bindings.DistinctBy(b => b.Address).Count() != board.Bindings.Length ||
            sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.BlackboardInputs is null ||
                c.BlackboardInputs.Any(p => p.Key == Guid.Empty || p.Value is null)))
        {
            throw Invalid();
        }
    }

    private static bool ValidDefinition(TimelineVariable variable) =>
        variable.Id != Guid.Empty && !string.IsNullOrWhiteSpace(variable.Name) &&
        Enum.IsDefined(variable.Kind) && variable.Choices is not null &&
        (variable.Kind == BlackboardKind.Asset) == variable.AssetKind.HasValue &&
        (variable.AssetKind is not { } type || Enum.IsDefined(type)) &&
        (variable.Kind != BlackboardKind.Enum || !variable.Choices.Any(string.IsNullOrWhiteSpace) &&
            variable.Choices.Distinct().Count() == variable.Choices.Length) &&
        variable.DefaultValue is not null && variable.Accepts(variable.DefaultValue);

    private static void Check(ProjectDocument document, TimelineVariable variable)
    {
        if (!ValidDefinition(variable) ||
            document.Sequence.Blackboard.Variables.Any(v => v.Id != variable.Id &&
                string.Equals(v.Name.Trim(), variable.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw Invalid();
        }
        if (variable.Kind is BlackboardKind.Asset or BlackboardKind.Font && variable.DefaultValue.AssetId is null &&
            document.Sequence.Blackboard.Bindings.Any(b => b.VariableId == variable.Id))
        {
            throw Invalid();
        }
        CheckValue(document, variable, variable.DefaultValue);
    }

    private static void CheckValue(ProjectDocument document, TimelineVariable variable, BlackboardValue value)
    {
        if (value is null || !variable.Accepts(value) || value.AssetId is { } id && (variable.Kind == BlackboardKind.Font
                ? !DefaultFonts.Choices(document).Any(f => f.Id == id)
                : !document.Assets.Any(a => a.Id == id && a.Kind == variable.AssetKind)))
        {
            throw Invalid();
        }
    }

    internal static InvalidDataException Invalid() => new(LanguageCatalog.Get("TimelineVariableInvalid"));
}
