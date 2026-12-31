using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Automation.McpPropertyRules;

namespace NanoVideo.Desktop.Automation;

internal static partial class McpPropertyTools
{
    public static Task<object> ReadAsync(McpCall call)
    {
        var args = new McpEditArguments(call.Args);
        var studio = call.Studio;
        var id = args.Id("objectId");
        var name = args.Optional("field");
        if (args.MaybeId("timelineId") is not { } timeline)
        {
            if (call.Name != "get_properties" || args.Has("instancePath") || args.Has("time"))
            {
                throw McpInputs.Invalid("timelineId");
            }
            return Task.FromResult(call.Page(Shared(studio, id, name, args.MaybeId("graphId")), "properties"));
        }
        if (args.Has("graphId") || !studio.Document.Timelines.Any(t => t.Id == timeline))
        {
            throw new McpFailure("invalid_reference", "Select an existing timeline.", new { timelineId = timeline });
        }
        var document = ProjectEditPlan.Select(studio.Document, timeline);
        if (document.Sequence.Controllers.Any(c => c.Id == id) && call.Name == "get_properties")
        {
            if (args.Has("instancePath") || args.Has("time") || name is not (null or "AssetId"))
            {
                throw McpInputs.Invalid("field");
            }
            return Task.FromResult(call.Page(new[] { DescribeAsset(studio, document, id, "AssetId") }, "properties"));
        }
        var target = new McpPropertyTarget(call.Name == "get_properties" ? BlackboardResolver.Apply(document) : document, args);
        if (call.Name == "list_keyframes")
        {
            var field = target.Field(studio, args.Text("field"));
            var domain = args.Optional("timeDomain") ?? "localSeconds";
            if (!field.Animatable || domain is not ("seconds" or "localSeconds" or "frame" or "sourceSeconds") ||
                domain == "sourceSeconds" && target.Clip is null)
            {
                throw McpInputs.Invalid(!field.Animatable ? "field" : "timeDomain");
            }
            return Task.FromResult(call.Page(field.Keys.Select(key => DescribeKey(target, key, domain)), "keyframes"));
        }
        var local = args.Has("time") ? target.LocalTime(args, "time") : 0;
        return Task.FromResult(call.Page(Inspect(studio, target, name, local), "properties"));
    }

    private static object DescribeKey(McpPropertyTarget target, Keyframe key, string timeDomain)
    {
        var seconds = target.TimelineSeconds(key.Time);
        var rate = target.Root.FrameRate;
        double time = timeDomain switch
        {
            "seconds" => seconds,
            "frame" => seconds * rate.Numerator / rate.Denominator,
            "sourceSeconds" => target.Clip!.SourceTime(key.Time + target.Start),
            _ => key.Time
        };
        return new
        {
            timeDomain, time, position = target.Position(key.Time),
            value = Channels(key.NumericValue),
            key.Interpolation, key.InTangent, key.OutTangent,
            interpolationY = key.IsVector ? key.InterpolationY : (InterpolationKind?)null,
            inTangentY = key.IsVector ? key.InTangentY : (double?)null,
            outTangentY = key.IsVector ? key.OutTangentY : (double?)null,
            interpolationZ = key.Channels == 3 ? key.InterpolationZ : (InterpolationKind?)null,
            inTangentZ = key.Channels == 3 ? key.InTangentZ : (double?)null,
            outTangentZ = key.Channels == 3 ? key.OutTangentZ : (double?)null
        };
    }

    private static IEnumerable<object> Inspect(StudioController studio, McpPropertyTarget target, string? filter, double local)
    {
        var id = target.ObjectId;
        var document = target.Root;
        var frame = new FramePropertySet(target.Document).At(local + target.Start);
        var seen = new HashSet<string>();
        var schema = target.Component is { } item ? studio.ComponentDescriptor(item.ScriptId) : null;
        if (target.Component is { } script && schema is not null)
        {
            foreach (var port in ComponentValues.Expand(schema.Inputs, script.Fields, includeGroups: true)
                .Where(input => input.Type is "Boolean" or "String" or "Enum" or "Series" or "List"))
            {
                if (filter is not null && filter != port.Id || !seen.Add(port.Id))
                {
                    continue;
                }
                var reason = LockedReason(target, port.Id);
                var overridden = script.Fields?.Values.ContainsKey(port.Id) == true ||
                    script.Fields?.Lists.ContainsKey(port.Id) == true || script.Series.ContainsKey(port.Id);
                object manual = port.Type switch
                {
                    "List" => ComponentValues.Items(script.Fields, port.Id),
                    "Series" => script.Series.GetValueOrDefault(port.Id) ?? Array.Empty<float>(),
                    "Boolean" => ComponentValues.Read(script.Fields, port).Value == "true",
                    _ => ComponentValues.Read(script.Fields, port).Value
                };
                yield return new
                {
                    objectId = id, target.InstancePath, field = port.Id, label = port.Name, type = port.Type.ToLowerInvariant(),
                    manual, port.Choices, boundVariableId = target.BoundVariable(port.Id), isOverride = overridden, isInherited = !overridden, inheritedFrom = script.ScriptId,
                    writable = reason is null, readOnlyReason = reason, animatable = false, drivable = false
                };
            }
        }
        var material = target.Effect?.Material;
        var parameters = material is null ? null : StudioController.MaterialFields(document, material.MaterialId).Fields;
        foreach (var field in target.Fields(studio))
        {
            var key = field.Address.Target.Property;
            if (filter is not null && FieldKey(filter) != key)
            {
                continue;
            }
            if (field.AssetKind.HasValue || field.ProjectFont)
            {
                if (field.Variable is { } input)
                {
                    if ((filter is null || filter == key) && seen.Add(key))
                    {
                        var blocked = LockedReason(target, key);
                        var isOverride = target.Clip!.BlackboardInputs.ContainsKey(input.Id);
                        yield return new
                        {
                            objectId = id, target.InstancePath, field = key, field.Label, type = "asset", field.AssetId,
                            variableId = input.Id, variableKind = input.Kind, boundVariableId = target.BoundVariable(key),
                            acceptedTypes = new[] { field.ProjectFont ? "Font" : field.AssetKind.ToString() },
                            defaultValue = VariableValue(input.DefaultValue), inheritedFrom = target.Clip.CompositionId,
                            isOverride, isInherited = !isOverride, writable = blocked is null, canOverride = blocked is null,
                            readOnlyReason = blocked, animatable = false, drivable = false
                        };
                    }
                    continue;
                }
                var raw = target.IsMaterial(key) ? "Textures." + key : target.Effect is not null ? "Bindings." + key : key;
                if (filter is not null && filter != raw && filter != key)
                {
                    throw McpInputs.Invalid("field");
                }
                if (seen.Add(raw))
                {
                    yield return DescribeAsset(studio, document, id, raw, target);
                }
                continue;
            }
            if (filter is not null && filter != key || !seen.Add(key))
            {
                continue;
            }
            var (minimum, maximum, unit) = Range(field);
            if (target.Parameter(key) is { } parameter)
            {
                (minimum, maximum) = (parameter.Minimum, parameter.Maximum);
            }
            if (target.GraphInput(key) is { Ports: [var graphPort] })
            {
                (minimum, maximum) = (graphPort.Minimum, graphPort.Maximum);
            }
            if (parameters?.FirstOrDefault(p => p.Name == key) is { } shader)
            {
                minimum = shader.Minimum;
                maximum = shader.Maximum;
            }
            if (schema?.ExpandInputs(target.Component!).FirstOrDefault(p => p.Id == key) is { } port)
            {
                (minimum, maximum, unit) = (port.Minimum, port.Maximum, port.Unit);
            }
            var (source, overridden) = Origin(target, key);
            var localOverride = target.Outer is null ? null : CompositionProperties.Local(target.Outer, target.Address(key));
            var reason = LockedReason(target, key);
            yield return new
            {
                objectId = id, target.InstancePath, field = key, field.Label, type = TypeName(field), minimum, maximum, unit,
                semantic = field.Layout?.Semantic, axes = field.Layout?.Axes, field.Choices,
                variableId = field.Variable?.Id, variableKind = field.Variable?.Kind, boundVariableId = target.BoundVariable(key),
                defaultValue = field.Variable is { } variable ? VariableValue(variable.DefaultValue) : null,
                manual = field.Value is { } value ? Channels(value) : field.Text, writable = reason is null, readOnlyReason = reason,
                inheritedFrom = source, isOverride = overridden, isInherited = source.HasValue && !overridden,
                canOverride = source.HasValue && reason is null, field.Animatable, field.Drivable, keyCount = field.Keys.Length,
                overridesKeys = localOverride?.Keys is not null, overridesDrivers = localOverride?.HasDrivers,
                drivers = field.Drivers.Select(d => new
                {
                    bindingId = d.Id, d.Operation, d.Enabled, d.ControllerId, d.Output, d.Channel, d.Weight, value = Channels(d.Value),
                    source = d.Source is { } reference ? new { reference.ObjectId, field = reference.Property } : null,
                    minimum = Channels(d.Minimum), maximum = Channels(d.Maximum), d.Mapping, d.Bypass
                }),
                sample = Sample(target, field, frame, local)
            };
        }
        if (target.Outer is null && target.Effect is { } effect &&
            document.Graphs.SingleOrDefault(g => g.Id == effect.GraphId)?.Definition is { } definition)
        {
            foreach (var port in definition.Ports.Where(port => port.Kind != LayerEffectPortKind.Value))
            {
                var key = port.Id.ToString("N");
                var field = "Bindings." + key;
                if (filter is not null && filter != field || !seen.Add(field))
                {
                    continue;
                }
                if (port.Kind == LayerEffectPortKind.Music)
                {
                    yield return new
                    {
                        objectId = id, field, port.Label, type = "controller", acceptedTypes = new[] { "MusicController" },
                        controllerId = effect.Bindings.TryGetValue(key, out var controller) ? (Guid?)controller : null,
                        writable = !target.Locked, readOnlyReason = LockedReason(target), canClear = false,
                        choices = document.Sequence.Controllers.Select(c => new { controllerId = c.Id, c.Name })
                    };
                }
                else
                {
                    yield return DescribeAsset(studio, document, id, field, target);
                }
            }
        }
        foreach (var property in References(studio, target))
        {
            if ((filter is null || filter == property) && seen.Add(property))
            {
                yield return DescribeAsset(studio, document, id, property, target);
            }
        }
        if (filter is not null && seen.Count == 0)
        {
            throw new McpFailure("invalid_reference", "Unknown property on the selected object.", new { objectId = id, field = filter });
        }
    }

    private static object Sample(McpPropertyTarget target, CompositionField field, PropertyFrame frame, double local)
    {
        var time = target.Position(local);
        if (target.BoundVariable(field.Address.Target.Property) is { } variableId)
        {
            return new { time, value = field.Value is { } input ? Channels(input) : field.Text, source = "timeline_variable", variableId };
        }
        if (field.Value is not { } manual)
        {
            return new { time, value = field.Text, source = "manual" };
        }
        if (target.Component is not null || !field.Animatable && !field.Drivable)
        {
            var curve = new AnimationCurve(field.Address.Target.Property, field.Keys);
            var number = field.Keys.Length == 0 ? manual : curve.EvaluateValue(local);
            return new { time, value = Channels(number), source = field.Keys.Length == 0 ? "manual" : "animation" };
        }
        if (!frame.TryEvaluate(field.Address.Target, out var result, out var error, manual))
        {
            return new { time, source = "unavailable", reason = error, baseValue = Channels(result.Base) };
        }
        var source = result.Steps.Length > 0 ? "driver" : field.Keys.Length == 0 ? "manual" : "animation";
        return new { time, baseValue = Channels(result.Base), value = Channels(result.Value), source };
    }

    private static (Guid? Source, bool Overridden) Origin(McpPropertyTarget target, string key)
    {
        if (target.Outer is { } outer)
        {
            return (outer.CompositionId, CompositionProperties.Local(outer, target.Address(key))?.HasValue == true);
        }
        if (target.Clip is { CompositionId: { } child } clip && TimelineBlackboard.TryGetId(key, out var id))
        {
            return (child, clip.BlackboardInputs.ContainsKey(id));
        }
        if (target.Effect is { } effect)
        {
            if (target.Parameter(key) is not null)
            {
                return (null, false);
            }
            return (target.IsMaterial(key) ? effect.Material?.MaterialId : effect.GraphId,
                effect.Material?.Values.ContainsKey(key) == true || effect.Parameters.ContainsKey(key) ||
                effect.VectorParameters.ContainsKey(key) || effect.ExtendedParameters?.ContainsKey(key) == true);
        }
        if (target.Component is { } component)
        {
            return (component.ScriptId, component.Parameters.ContainsKey(key));
        }
        if (target.Clip?.Text is { StyleId: not null } text && typeof(TextStyle).GetProperty(key) is not null)
        {
            return (text.StyleId, text.Overrides.Contains(key));
        }
        return (null, false);
    }

    private static string? LockedReason(McpPropertyTarget? target, string? key = null) => target switch
    {
        { Locked: true } => "track_locked",
        { Component: not null, Outer: not null } => "nested_component",
        { Outer: not null } when key is not null && TimelineBlackboard.TryGetId(key, out _) => "nested_input",
        not null when key is not null && target.BoundVariable(key) is not null => "timeline_variable",
        _ => null
    };

    private static string TypeName(CompositionField field) =>
        field.Text is not null ? "string" : field.Toggle ? "toggle" : field.Color ? "argb" :
            field.Value?.Count == 1 ? "number" : "vector" + field.Value?.Count;
}
