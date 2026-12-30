using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument EditKey(McpPropertyTarget target, McpEditArguments input, string op, string key)
    {
        var field = target.Field(call.Studio, key);
        if (!field.Animatable || field.Value is not { } value || value.Count > 2)
        {
            throw McpInputs.Invalid("field");
        }
        var time = target.LocalTime(input, "time");
        var replace = op != "key_set" || input.Has("oldTime");
        var oldTime = input.Has("oldTime") ? target.LocalTime(input, "oldTime") : time;
        var curve = new AnimationCurve(key, field.Keys);
        var previous = replace ? curve.KeyAt(oldTime) : null;
        if (replace && previous is null)
        {
            throw new McpFailure("invalid_reference", "There is no key at the specified position.",
                new { target.ObjectId, field = key, position = target.Position(oldTime) });
        }
        if (op != "key_remove" && curve.KeyAt(time) is { } existing && existing != previous)
        {
            throw new McpFailure("key_conflict", "An existing key must be explicitly addressed by oldTime.",
                new { target.ObjectId, field = key, position = target.Position(existing.Time) });
        }
        Keyframe? next = null;
        if (op == "key_move")
        {
            next = previous! with { Time = time };
        }
        else if (op == "key_set")
        {
            var component = input.Optional("component");
            if (component is not (null or "x" or "y") || component is not null && value.Count != 2 ||
                (component is not null || value.Count == 1) && (input.Has("interpolationY") ||
                    input.Has("inTangentY") || input.Has("outTangentY")))
            {
                throw McpInputs.Invalid("component");
            }
            var number = input.Value("value");
            if (component is not null)
            {
                if (number.Count != 1)
                {
                    throw McpInputs.Invalid("value");
                }
                if (previous is null && curve.IsVector)
                {
                    curve = curve.InsertVectorKey(time);
                    previous = curve.KeyAt(time);
                }
                var vector = previous ?? new Keyframe(time, value.Vector);
                var axis = component == "y" ? 1 : 0;
                var scalar = UpdateTangents(input, vector.Component(axis) with { Value = number.X });
                next = vector.WithComponent(axis, scalar) with { Time = time };
                number = next.Vector;
            }
            else
            {
                if (number.Count != value.Count)
                {
                    throw McpInputs.Invalid("value");
                }
                var basis = previous ?? new Keyframe(time, 0);
                next = UpdateTangents(input, number.Count == 1
                    ? basis with { Time = time, Value = number.X }
                    : basis with { Time = time, Vector = number.Vector });
            }
            McpPropertyRules.CheckValue(field, number);
            if (target.Component is not null)
            {
                CheckComponentValue(target, key, number);
            }
            if (target.Effect is not null)
            {
                target.CheckEffectValue(key, number);
            }
            if (target.IsMaterial(key) && target.Effect?.Material is { } material)
            {
                StudioController.SetMaterialValue(target.Document, material.MaterialId, key, number, target.ObjectId);
            }
        }
        var keys = TimelineProperties.SetKey([curve], key, oldTime, next).SingleOrDefault()?.Keys ?? [];
        var id = target.ObjectId;
        results.Add(new { op, objectId = id, field = key, target.InstancePath, time = target.Position(time), keyCount = keys.Length });
        if (target.Outer is not null)
        {
            return target.Override(key, edit => edit with { Keys = keys });
        }
        AnimationCurve[] Update(AnimationCurve[] curves)
        {
            var others = curves.Where(c => c.Property != key);
            return keys.Length == 0 ? [.. others] : [.. others, new(key, keys)];
        }
        var sequence = target.Root.Sequence;
        if (target.Component is not null)
        {
            sequence = ComponentEdits.Change(sequence, target.Clip?.Id ?? target.Track.Id, id, c => c with { Curves = Update(c.Curves) });
        }
        else if (target.Effect is not null)
        {
            sequence = TimelineProperties.ChangeEffect(sequence, id, e => e with { Curves = Update(e.Curves) });
        }
        else if (target.Clip is not null)
        {
            sequence = TimelineProperties.ChangeClip(sequence, id, c => c with { Curves = Update(c.Curves) });
        }
        else
        {
            sequence = TimelineProperties.ChangeTrack(sequence, id, t => t with { Curves = Update(t.Curves) });
        }
        return target.Root with { Sequence = sequence };
    }

    private static Keyframe UpdateTangents(McpEditArguments input, Keyframe key) => key with
    {
        Interpolation = input.Has("interpolation") ? input.Kind<InterpolationKind>("interpolation") : key.Interpolation,
        InTangent = input.Has("inTangent") ? input.Number("inTangent") : key.InTangent,
        OutTangent = input.Has("outTangent") ? input.Number("outTangent") : key.OutTangent,
        InterpolationY = input.Has("interpolationY") ? input.Kind<InterpolationKind>("interpolationY") : key.InterpolationY,
        InTangentY = input.Has("inTangentY") ? input.Number("inTangentY") : key.InTangentY,
        OutTangentY = input.Has("outTangentY") ? input.Number("outTangentY") : key.OutTangentY
    };
}
