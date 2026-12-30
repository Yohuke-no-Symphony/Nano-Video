using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

public sealed partial class MusicReplacementPlan
{
    private TimelineSequence Route(TimelineSequence sequence, Guid assetId, BeatMap? beats,
        IReadOnlySet<MusicReplacementInput> follow)
    {
        var resolved = beats ?? ExistingBeats(assetId) ?? BeatMap.Empty;
        var controllers = new List<MusicController>();
        var redirects = new Dictionary<(Guid Owner, Guid Driver), Guid>();
        var selected = follow.ToLookup(item => item.ControllerId);
        var all = Inputs.ToLookup(item => item.ControllerId);
        foreach (var controller in sequence.Controllers)
        {
            var affected = selected[controller.Id].ToArray();
            if (FollowsTrack(controller))
            {
                // Save corrections per asset. Give a new song an explicit empty map so it cannot inherit the previous song's fallback beats.
                controllers.Add(controller.AssetBeats.ContainsKey(assetId) ? controller :
                    controller with { AssetBeats = new(controller.AssetBeats) { [assetId] = resolved } });
                continue;
            }
            if (affected.Length == 0)
            {
                controllers.Add(controller);
                continue;
            }
            var current = controller;
            if (affected.Length != all[controller.Id].Count())
            {
                controllers.Add(controller);
                current = controller with
                {
                    Id = isolatedIds[controller.Id], Name = $"{controller.Name} · {Track.Name}"
                };
                foreach (var item in affected)
                {
                    redirects[(item.OwnerId, item.BindingId)] = current.Id;
                }
            }
            var maps = new Dictionary<Guid, BeatMap>(current.AssetBeats);
            if (current.Beats != null)
            {
                maps[PreviousId] = current.Beats;
            }
            maps[assetId] = assetId == PreviousId ? current.Beats ?? resolved : resolved;
            controllers.Add(current with { TrackId = Track.Id, AssetId = null, Beats = null, AssetBeats = maps });
        }
        if (!controllers.SequenceEqual(sequence.Controllers))
        {
            sequence = sequence with { Controllers = [.. controllers] };
        }
        var graphInputs = selected[null].ToLookup(item => item.OwnerId);
        if (redirects.Count == 0 && graphInputs.Count == 0)
        {
            return sequence;
        }

        PropertyDriver Driver(Guid owner, PropertyDriver item) =>
            redirects.TryGetValue((owner, item.Id), out var next) ? item with { ControllerId = next } : item;

        Dictionary<string, PropertyDriver[]> Drivers(Guid owner, Dictionary<string, PropertyDriver[]> source) =>
            !source.Values.SelectMany(list => list).Any(item => redirects.ContainsKey((owner, item.Id))) ? source :
                source.ToDictionary(pair => pair.Key, pair => pair.Value.Select(item => Driver(owner, item)).ToArray());

        ScriptComponent[] Components(ScriptComponent[] source)
        {
            var affected = source.Where(component =>
                component.Music.Values.Any(item => redirects.ContainsKey((component.Id, item.Id)))).ToHashSet();
            return affected.Count == 0 ? source : source.Select(component => !affected.Contains(component) ? component :
                component with
                {
                    Music = component.Music.ToDictionary(pair => pair.Key, pair => Driver(component.Id, pair.Value))
                }).ToArray();
        }

        EffectInstance Effect(EffectInstance instance)
        {
            var drivers = Drivers(instance.Id, instance.Drivers);
            var result = drivers == instance.Drivers ? instance : instance with { Drivers = drivers };
            foreach (var key in instance.Bindings.Keys)
            {
                if (Guid.TryParse(key, out var port) && redirects.TryGetValue((instance.Id, port), out var next))
                {
                    result = result.Bind(key, next);
                }
            }
            foreach (var input in graphInputs[instance.Id])
            {
                var graph = Original.Graphs.Single(item => item.Id == instance.GraphId);
                var node = graph.Graph.Nodes.SingleOrDefault(item => item.Id == input.BindingId);
                var key = input.BindingId.ToString("N");
                var sources = (node == null ? instance.Sources(key) : SourceResolver.Resolve(instance, node))
                    .Select(id => id == PreviousId ? Target.Id : id).Distinct().ToArray();
                if (!result.Bindings.ContainsKey(key) && result.Bindings.ContainsKey(input.BindingId.ToString()))
                {
                    key = input.BindingId.ToString();
                }
                result = result.Bind(key, sources[0]);
                if (sources.Length > 1)
                {
                    result = result with { AdditionalBindings = new(result.AdditionalBindings) { [key] = sources[1..] } };
                }
            }
            return result;
        }

        Clip RouteClip(Clip clip)
        {
            var drivers = Drivers(clip.Id, clip.Drivers);
            var components = Components(clip.Components);
            return drivers == clip.Drivers && components == clip.Components ? clip :
                clip with { Drivers = drivers, Components = components };
        }

        Track RouteTrack(Track track)
        {
            var drivers = Drivers(track.Id, track.Drivers);
            var components = Components(track.Components);
            return drivers == track.Drivers && components == track.Components ? track :
                track with { Drivers = drivers, Components = components };
        }

        var routed = ClipBindings.MapOwners(sequence, Effect, RouteClip, RouteTrack);
        foreach (var (before, after) in sequence.Tracks.Zip(routed.Tracks))
        {
            if (before != after && TimelineProperties.IsLocked(sequence, before))
            {
                throw new InvalidOperationException($"{before.Name} · {LanguageCatalog.Get("SequenceTrackLocked")}");
            }
        }
        return routed;
    }
}
