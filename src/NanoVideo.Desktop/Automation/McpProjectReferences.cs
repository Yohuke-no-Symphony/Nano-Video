using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Automation;

internal static class McpProjectReferences
{
    internal static IEnumerable<McpReference> Find(ProjectDocument document, Guid target, CancellationToken token)
    {
        var definitions = document.Graphs.Select(g => g.Id).Concat(document.Resources.Select(r => r.Id))
            .Concat(document.Scripts.Select(s => s.Id)).ToArray();
        if (!definitions.Contains(target) && !document.Assets.Any(a => a.Id == target) && !GraphPresets.All.Any(g => g.Id == target) &&
            !document.Timelines.Any(t => t.Id == target || ProjectReferences.Effects(t.Sequence).Any(e => e.Id == target) ||
                t.Sequence.Tracks.SelectMany(track => track.Clips).Any(c => c.SuspendedGenerators?.Any(e => e.Id == target) == true) ||
                ProjectReferences.Components(t.Sequence).Any(component => component.Id == target)))
        {
            throw new McpFailure("invalid_reference", "The target does not exist in this project.", new { target });
        }
        var edges = definitions.SelectMany(owner => AssetRelations.Dependencies(document, owner)
            .Distinct().Select(dependency => (owner, dependency))).ToLookup(edge => edge.dependency);
        var affected = new HashSet<Guid> { target };
        var queue = new Queue<Guid>();
        queue.Enqueue(target);
        while (queue.TryDequeue(out var dependency))
        {
            token.ThrowIfCancellationRequested();
            foreach (var edge in edges[dependency])
            {
                if (affected.Add(edge.owner))
                {
                    queue.Enqueue(edge.owner);
                }
                yield return new(edge.owner, "definition", dependency, DefinitionId: edge.owner);
            }
        }

        var parents = document.Timelines.SelectMany(t => t.Sequence.Tracks.SelectMany(track => track.Clips)
            .Where(c => c.CompositionId.HasValue).Select(c => (parent: t.Id, instance: c.Id, child: c.CompositionId!.Value)))
            .ToLookup(edge => edge.child);
        foreach (var timeline in document.Timelines)
        {
            foreach (var usage in Uses(timeline))
            {
                if (!affected.Contains(usage.SourceId))
                {
                    continue;
                }
                var instances = new Stack<McpReference>();
                instances.Push(usage);
                while (instances.TryPop(out var current))
                {
                    token.ThrowIfCancellationRequested();
                    yield return current;
                    foreach (var parent in parents[current.TimelineId!.Value])
                    {
                        if (!current.InstancePath.Contains(parent.instance))
                        {
                            instances.Push(current with
                            {
                                TimelineId = parent.parent, InstancePath = [parent.instance, .. current.InstancePath]
                            });
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<McpReference> Uses(TimelineDocument timeline)
    {
        if (timeline.MasterId is { } master)
        {
            yield return new(timeline.Id, "master", master, timeline.Id);
        }
        if (timeline.Variant is { } variant)
        {
            yield return new(timeline.Id, "variantSource", variant.SourceId, timeline.Id);
        }
        foreach (var controller in timeline.Sequence.Controllers)
        {
            if (controller.AssetId is { } asset)
            {
                yield return new(controller.Id, "musicSource", asset, timeline.Id);
            }
            foreach (var id in controller.AssetBeats.Keys)
            {
                yield return new(controller.Id, "assetBeats", id, timeline.Id);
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

    private static IEnumerable<McpReference> Layer(Track track, Clip? clip, Guid timeline)
    {
        McpReference Use(Guid owner, string property, Guid source) => new(owner, property, source, timeline, track.Id, clip?.Id);
        IEnumerable<McpReference> OverrideReferences(Guid owner, CompositionOverride edit)
        {
            var field = edit.Address.Target.Property;
            if (edit.AssetId is { } asset)
            {
                yield return Use(owner, field, asset);
            }
            if (edit.FontResourceId is { } resource)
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
        IEnumerable<McpReference> Drivers(Guid owner, Dictionary<string, PropertyDriver[]> drivers)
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
            if (clip.Text?.StyleId is { } style)
            {
                yield return Use(clip.Id, "textStyle", style);
            }
            if (clip.Text?.FontAssetId is { } font)
            {
                yield return Use(clip.Id, "font", font);
            }
            foreach (var fontId in clip.Text?.Runs.Select(run => run.Style.FontAssetId).OfType<Guid>() ?? [])
            {
                yield return Use(clip.Id, "runFont", fontId);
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
        IEnumerable<McpReference> EffectReferences(EffectInstance effect)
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
