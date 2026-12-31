using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class SequenceCopy
{
    internal static void Register(TimelineSequence sequence, Dictionary<Guid, Guid> ids, bool preserveIds = false)
    {
        var local = sequence.Tracks.SelectMany(t => t.Clips).SelectMany(c => c.PropertyOverrides
                .Concat(c.SuspendedOverrides?.Select(item => item.Edit) ?? []))
            .SelectMany(p => p.LocalDrivers.Concat(p.Drivers ?? []));
        var generators = ProjectReferences.SuspendedGenerators(sequence).ToArray();
        var saved = generators.SelectMany(effect => effect.Drivers.Values).SelectMany(group => group);
        foreach (var id in ProjectReferences.LocalSources(sequence)
            .Concat(ProjectReferences.Effects(sequence).Concat(generators).Select(e => e.Id))
            .Concat(ProjectReferences.Drivers(sequence).Concat(local).Concat(saved).Select(d => d.Id)))
        {
            ids.TryAdd(id, preserveIds ? id : Guid.NewGuid());
        }
    }

    internal static TimelineSequence Duplicate(TimelineSequence source,
        IReadOnlyDictionary<Guid, Guid>? assets = null, IReadOnlyDictionary<Guid, Guid>? graphs = null,
        Func<Guid, string, string>? portId = null, IReadOnlyDictionary<Guid, Guid>? sources = null,
        IDictionary<Guid, Guid>? links = null, bool preserveIds = false,
        IReadOnlyDictionary<Guid, Guid>? effectGraphs = null)
    {
        var local = sources is null
            ? ProjectReferences.LocalSources(source).ToDictionary(id => id, id => preserveIds ? id : Guid.NewGuid())
            : new Dictionary<Guid, Guid>(sources);
        var effects = ProjectReferences.Effects(source).Concat(ProjectReferences.SuspendedGenerators(source)).ToDictionary(e => e.Id);
        foreach (var id in effects.Keys)
        {
            local.TryAdd(id, preserveIds ? id : Guid.NewGuid());
        }
        string Input(string key) => TimelineBlackboard.RemapKey(key, local);
        PropertyReference Source(PropertyReference address)
        {
            if (TimelineBlackboard.TryGetId(address.Property, out _))
            {
                return address with { Property = Input(address.Property) };
            }
            var graph = effects.GetValueOrDefault(address.ObjectId)?.GraphId ?? effectGraphs?.GetValueOrDefault(address.ObjectId);
            return graph is { } id && id != Guid.Empty && portId is not null
                ? address with { Property = portId(id, address.Property) } : address;
        }

        links ??= new Dictionary<Guid, Guid>();
        Guid Resolve(Guid id) => local.TryGetValue(id, out var copy) ? copy : assets?.GetValueOrDefault(id, id) ?? id;
        Guid? Link(Guid? link)
        {
            if (link is not { } id)
            {
                return null;
            }
            if (!links.TryGetValue(id, out var mapped))
            {
                mapped = Guid.NewGuid();
                links.Add(id, mapped);
            }
            return mapped;
        }

        AnimationCurve[] Curves(AnimationCurve[] curves) =>
            curves.Select(curve => curve with { Property = Input(curve.Property), Keys = [.. curve.Keys] }).ToArray();

        TextStyle Style(TextStyle style) => style with
        {
            FontAssetId = style.FontAssetId is { } font ? Resolve(font) : null
        };

        TextLayer Text(TextLayer text) => ((TextLayer)Style(text)) with
        {
            StyleId = text.StyleId is { } id ? Resolve(id) : null,
            Overrides = [.. text.Overrides],
            Runs = text.Runs.Select(run => run with { Style = Style(run.Style), Fields = [.. run.Fields] }).ToArray()
        };

        EffectInstance Effect(EffectInstance effect)
        {
            string Port(string key) => portId?.Invoke(effect.GraphId, key) ?? key;
            return effect with
            {
                Id = local[effect.Id],
                GraphId = graphs?.GetValueOrDefault(effect.GraphId, effect.GraphId) ?? effect.GraphId,
                Material = effect.Material?.Copy(Resolve),
                Parameters = effect.Parameters.ToDictionary(p => Port(p.Key), p => p.Value),
                VectorParameters = effect.VectorParameters.ToDictionary(p => Port(p.Key), p => p.Value),
                Drivers = PropertyDriver.Remap(effect.Drivers, local, preserveIds, Port, Source),
                Bakes = PropertyBake.Copy(effect.Bakes, Port),
                GroupOverrides = effect.GroupOverrides.ToDictionary(p => Port(p.Key),
                    p => assets is null ? p.Value : p.Value.RemapAssets(assets)),
                Bindings = effect.Bindings.ToDictionary(p => Port(p.Key), p => Resolve(p.Value)),
                AdditionalBindings = effect.AdditionalBindings.ToDictionary(p => Port(p.Key), p => p.Value.Select(Resolve).ToArray()),
                Curves = effect.Curves.Select(c => c with { Property = Port(c.Property), Keys = [.. c.Keys] }).ToArray()
            };
        }

        return source with
        {
            AlignmentMarkerId = source.AlignmentMarkerId is { } marker ? Resolve(marker) : null,
            Blackboard = new()
            {
                Variables = source.Blackboard.Variables.Select(v => v with
                {
                    Id = Resolve(v.Id), DefaultValue = v.DefaultValue.Copy(Resolve), Choices = [.. v.Choices]
                }).ToArray(),
                Bindings = source.Blackboard.Bindings.Select(b => b with
                {
                    VariableId = Resolve(b.VariableId), Address = b.Address.Copy(local, Source)
                }).ToArray()
            },
            Parameters = source.Parameters.Select(parameter => parameter with
            {
                Id = preserveIds ? parameter.Id : Guid.NewGuid(),
                Address = parameter.Address.Copy(local, Source)
            }).ToArray(),
            Controllers = source.Controllers.Select(controller => controller with
            {
                Id = Resolve(controller.Id),
                AssetId = controller.AssetId is { } asset ? Resolve(asset) : null,
                TrackId = controller.TrackId is { } track ? Resolve(track) : null,
                AssetBeats = controller.AssetBeats.ToDictionary(p => Resolve(p.Key),
                    p => p.Value with { Points = [.. p.Value.Points] }),
                Beats = controller.Beats is { } beats ? beats with { Points = [.. beats.Points] } : null
            }).ToArray(),
            Markers = source.Markers.Select(marker => marker with { Id = local[marker.Id] }).ToArray(),
            Tracks = source.Tracks.Select(track => track with
            {
                Id = local[track.Id],
                InspectorOrder = ComponentOrderKey.Remap(track.InspectorOrder, local),
                Components = track.Components.Select(component => component.Copy(Resolve, preserveIds)).ToArray(),
                ParentId = track.ParentId is { } parent ? local[parent] : null,
                Curves = Curves(track.Curves),
                Drivers = PropertyDriver.Remap(track.Drivers, local, preserveIds, mapSource: Source),
                Bakes = PropertyBake.Copy(track.Bakes),
                Effects = track.Effects.Select(Effect).ToArray(),
                Clips = track.Clips.Select(clip => clip with
                {
                    Id = local[clip.Id], AssetId = clip.AssetId is { } id ? Resolve(id) : null,
                    InspectorOrder = ComponentOrderKey.Remap(clip.InspectorOrder, local),
                    Components = clip.Components.Select(component => component.Copy(Resolve, preserveIds)).ToArray(),
                    QueueSourceId = clip.QueueSourceId is { } queue ? Resolve(queue) : null,
                    Rig = clip.Rig?.Remap(Resolve),
                    SuspendedRigs = clip.SuspendedRigs?.Select(r => r with
                    {
                        Instance = r.Instance.Remap(Resolve), Curves = Curves(r.Curves),
                        Drivers = PropertyDriver.Remap(r.Drivers, local, preserveIds, Input, Source),
                        Bakes = PropertyBake.Copy(r.Bakes, Input)
                    }).ToArray(),
                    Text = clip.Text is { } text ? Text(text) : null,
                    CompositionId = clip.CompositionId is { } child ? Resolve(child) : null,
                    BlackboardInputs = clip.BlackboardInputs.ToDictionary(p => Resolve(p.Key), p => p.Value.Copy(Resolve)),
                    TextOverrides = clip.TextOverrides.ToDictionary(p => Resolve(p.Key), p => p.Value),
                    ImageOverrides = clip.ImageOverrides.ToDictionary(p => Resolve(p.Key), p => Resolve(p.Value)),
                    PropertyOverrides = clip.PropertyOverrides.Select(p => p.Copy(local, Source, Resolve, preserveIds)).ToArray(),
                    SuspendedOverrides = clip.SuspendedOverrides?.Select(item => item with
                    {
                        CompositionId = Resolve(item.CompositionId),
                        ParentVariableId = item.ParentVariableId is { } parent ? Resolve(parent) : null,
                        InputBakes = item.InputBakes is { } bakes ? PropertyBake.Copy(
                            new Dictionary<string, PropertyBake[]> { [item.Edit.Address.Target.Property] = bakes }, Input).Values.Single() : null,
                        Edit = item.Edit.Copy(local, Source, Resolve, preserveIds)
                    }).ToArray(),
                    StyleLink = Link(clip.StyleLink), AnimationLink = Link(clip.AnimationLink), EffectsLink = Link(clip.EffectsLink),
                    Shape = clip.Shape is { } shape ? shape with { Points = [.. shape.Points] } : null,
                    Mask = clip.Mask is { } mask ? mask with { Points = [.. mask.Points] } : null,
                    Curves = Curves(clip.Curves),
                    Drivers = PropertyDriver.Remap(clip.Drivers, local, preserveIds, Input, Source),
                    Bakes = PropertyBake.Copy(clip.Bakes, Input),
                    Generator = clip.Generator is { } generator ? Effect(generator) : null,
                    SuspendedGenerators = clip.SuspendedGenerators?.Select(Effect).ToArray(),
                    Effects = clip.Effects.Select(Effect).ToArray()
                }).ToArray(),
                Transitions = track.Transitions.Select(t => t with
                {
                    Id = preserveIds ? t.Id : Guid.NewGuid(), LeftId = local[t.LeftId], RightId = local[t.RightId], Effect = Effect(t.Effect)
                }).ToArray()
            }).ToArray()
        };
    }
}
