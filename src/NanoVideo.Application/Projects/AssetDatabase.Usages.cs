using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static partial class AssetDatabase
{
    /// <summary>All timeline reference points, including local objects for tracking components and nested compositions per instance.</summary>
    public static IEnumerable<AssetUsage> TimelineUsages(TimelineDocument timeline)
    {
        if (timeline.Variant is { } variant)
        {
            yield return new(timeline.Id, timeline.Id, "variantSource", variant.SourceId);
        }
        foreach (var variable in timeline.Sequence.Blackboard.Variables)
        {
            if (variable.DefaultValue.AssetId is { } asset)
            {
                yield return new(timeline.Id, timeline.Id, TimelineBlackboard.Key(variable.Id), asset);
            }
        }
        foreach (var controller in timeline.Sequence.Controllers)
        {
            if (controller.AssetId is { } asset)
            {
                yield return new(timeline.Id, controller.Id, "musicSource", asset);
            }
            foreach (var id in controller.AssetBeats.Keys)
            {
                yield return new(timeline.Id, controller.Id, "assetBeats", id);
            }
        }
        foreach (var track in timeline.Sequence.Tracks)
        {
            foreach (var item in Layer(track, null, timeline.Id))
            {
                yield return item;
            }
            foreach (var clip in track.Clips)
            {
                foreach (var item in Layer(track, clip, timeline.Id))
                {
                    yield return item;
                }
            }
        }
    }

    private static IEnumerable<AssetUsage> Layer(Track track, Clip? clip, Guid timeline)
    {
        AssetUsage Use(Guid owner, string property, Guid source) => new(timeline, owner, property, source, track.Id, clip?.Id);
        IEnumerable<AssetUsage> OverrideReferences(Guid owner, CompositionOverride edit)
        {
            var field = edit.Address.Target.Property;
            if (edit.AssetId is { } asset)
            {
                yield return Use(owner, field, asset);
            }
            if (edit.FontAssetId is { } resource)
            {
                yield return Use(owner, field, resource);
            }
            foreach (var driver in (edit.Drivers ?? []).Concat(edit.EditedDrivers).Concat(edit.LocalDrivers))
            {
                if (driver.ControllerId is { } controller)
                {
                    yield return Use(owner, field, controller);
                }
                if (driver.Source is { } source)
                {
                    yield return Use(owner, field, source.ObjectId);
                }
            }
        }
        IEnumerable<AssetUsage> Drivers(Guid owner, Dictionary<string, PropertyDriver[]> drivers)
        {
            foreach (var (field, bindings) in drivers)
            {
                foreach (var binding in bindings)
                {
                    if (binding.ControllerId is { } controller)
                    {
                        yield return Use(owner, field, controller);
                    }
                    if (binding.Source is { } source)
                    {
                        yield return Use(owner, field, source.ObjectId);
                    }
                }
            }
        }
        foreach (var usage in Drivers(clip?.Id ?? track.Id, clip?.Drivers ?? track.Drivers))
        {
            yield return usage;
        }
        if (clip is not null)
        {
            if (clip.AssetId is { } source)
            {
                yield return Use(clip.Id, "asset", source);
            }
            if (clip.CompositionId is { } composition)
            {
                yield return Use(clip.Id, "composition", composition);
            }
            if (clip.Text is { } text)
            {
                foreach (var reference in ResourceReferences.TextReferences(text))
                {
                    yield return Use(clip.Id, reference.Field, reference.Id);
                }
            }
            if (clip.Rig is { } rig)
            {
                foreach (var reference in rig.References())
                {
                    yield return Use(clip.Id, "rig", reference);
                }
            }
            foreach (var saved in clip.SuspendedRigs ?? [])
            {
                foreach (var reference in saved.Instance.References())
                {
                    yield return Use(clip.Id, "rig", reference) with { Suspended = true };
                }
            }
            foreach (var (id, input) in clip.BlackboardInputs)
            {
                if (input.AssetId is { } assetId)
                {
                    yield return Use(clip.Id, TimelineBlackboard.Key(id), assetId);
                }
            }
            foreach (var image in clip.ImageOverrides.Values)
            {
                yield return Use(clip.Id, "imageOverride", image);
            }
            foreach (var edit in clip.PropertyOverrides)
            {
                foreach (var usage in OverrideReferences(clip.Id, edit))
                {
                    yield return usage with { OverrideId = edit.Id };
                }
            }
            foreach (var saved in clip.SuspendedOverrides ?? [])
            {
                var savedSource = Use(clip.Id, "composition", saved.CompositionId);
                foreach (var usage in OverrideReferences(clip.Id, saved.Edit).Prepend(savedSource))
                {
                    yield return usage with { OverrideId = saved.Edit.Id, Suspended = true };
                }
            }
        }
        foreach (var component in clip?.Components ?? track.Components)
        {
            yield return Use(clip?.Id ?? track.Id, "component", component.Id);
            yield return Use(component.Id, "script", component.ScriptId);
            foreach (var (key, id) in component.Objects)
            {
                yield return Use(component.Id, key, id);
            }
        }
        IEnumerable<AssetUsage> EffectReferences(EffectInstance effect)
        {
            yield return Use(clip?.Id ?? track.Id, "effect", effect.Id);
            yield return Use(effect.Id, "graph", effect.GraphId);
            foreach (var usage in Drivers(effect.Id, effect.Drivers))
            {
                yield return usage;
            }
            foreach (var key in effect.Bindings.Keys)
            {
                foreach (var id in effect.Sources(key))
                {
                    yield return Use(effect.Id, key, id);
                }
            }
            if (effect.Material is { } material)
            {
                yield return Use(effect.Id, "material", material.MaterialId);
                foreach (var (key, texture) in material.Textures)
                {
                    yield return Use(effect.Id, key, texture);
                }
            }
        }
        var effects = clip is null ? track.Effects.Concat(track.Transitions.Select(t => t.Effect)) :
            clip.Generator is { } generator ? clip.Effects.Prepend(generator) : clip.Effects;
        foreach (var reference in effects.SelectMany(EffectReferences))
        {
            yield return reference;
        }
        foreach (var reference in (clip?.SuspendedGenerators ?? []).SelectMany(EffectReferences))
        {
            yield return reference with { Suspended = true };
        }
    }
}
