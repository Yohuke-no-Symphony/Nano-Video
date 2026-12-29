using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

public sealed partial class MusicReplacementPlan
{
    private MusicReplacementInput[] DiscoverInputs()
    {
        var sequence = Original.Sequence;
        var controllers = sequence.Controllers.ToDictionary(item => item.Id);
        var graphs = Original.Graphs.ToDictionary(item => item.Id);
        var inputs = new List<MusicReplacementInput>();
        var references = ProjectReferences.ControllerBindings(Original).ToLookup(driver => driver.ControllerId!.Value);
        var local = new Dictionary<Guid, int>();

        void Bind(Guid owner, string name, string port, PropertyDriver driver)
        {
            if (driver.ControllerId is not { } id || !controllers.TryGetValue(id, out var controller))
            {
                return;
            }
            var route = FollowsTrack(controller) ? MusicInputRoute.Track :
                controller.AssetId == PreviousId ? MusicInputRoute.Direct : MusicInputRoute.Independent;
            var label = $"{name} · {Localized("Channel", port)} ← {controller.Name} / {Localized("Music", driver.Output)}";
            inputs.Add(new(owner, driver.Id, label, route, id));
            local[id] = local.GetValueOrDefault(id) + 1;
        }

        void Owner(Guid id, string name, Dictionary<string, PropertyDriver[]> drivers, ScriptComponent[] components)
        {
            names[id] = name;
            foreach (var (port, list) in drivers)
            {
                foreach (var item in list)
                {
                    Bind(id, name, port, item);
                }
            }
            foreach (var component in components)
            {
                foreach (var (port, item) in component.Music)
                {
                    Bind(component.Id, name, port, item);
                }
            }
        }

        foreach (var track in sequence.Tracks)
        {
            Owner(track.Id, track.Name, track.Drivers, track.Components);
            foreach (var clip in track.Clips)
            {
                Owner(clip.Id, clip.Name, clip.Drivers, clip.Components);
            }
            foreach (var effect in TimelineProperties.Instances(track))
            {
                var graph = graphs.GetValueOrDefault(effect.GraphId);
                var host = track.Clips.FirstOrDefault(c => c.Generator == effect || c.Effects.Contains(effect));
                var name = graph == null ? track.Name : $"{host?.Name ?? track.Name} · {graph.Name}";
                Owner(effect.Id, name, effect.Drivers, []);
                if (graph == null)
                {
                    continue;
                }
                foreach (var driver in ProjectReferences.LayerControllers(graph, effect))
                {
                    var port = graph.Definition!.Ports.Single(item => item.Id == driver.Id);
                    Bind(effect.Id, name, port.Label, driver);
                }
                var audio = graph.Graph.Nodes.Where(node => SourceResolver.InputKind(node) == AssetKind.Audio)
                    .Select(node => (node.Id, node.Label, Sources: SourceResolver.Resolve(effect, node)));
                var exposed = (graph.Definition?.Ports ?? []).Where(port => port.Kind == LayerEffectPortKind.Audio)
                    .Select(port => (port.Id, port.Label, Sources: effect.Sources(port.Id.ToString("N"))));
                foreach (var (id, title, sources) in audio.Concat(exposed))
                {
                    var label = $"{name} · {title}";
                    if (sources.Contains(PreviousId))
                    {
                        inputs.Add(new(effect.Id, id, label, MusicInputRoute.Direct));
                    }
                    if (sources.Any(id => id == Track.Id || id == Target.Id))
                    {
                        inputs.Add(new(effect.Id, id, label, MusicInputRoute.Track));
                    }
                    if (sources.Any(id => id != PreviousId && id != Target.Id && id != Track.Id))
                    {
                        inputs.Add(new(effect.Id, id, label, MusicInputRoute.Independent));
                    }
                }
            }
        }
        foreach (var controller in controllers.Values)
        {
            var count = references[controller.Id].Count() - local.GetValueOrDefault(controller.Id);
            if (count > 0)
            {
                var label = LanguageCatalog.Format("ReplaceMusicNested", controller.Name, count);
                inputs.Add(new(controller.Id, controller.Id, label,
                    FollowsTrack(controller) ? MusicInputRoute.Track : MusicInputRoute.Nested, controller.Id));
            }
            if (controller.AssetId == PreviousId)
            {
                isolatedIds[controller.Id] = Guid.NewGuid();
            }
        }
        return [.. inputs];
    }

    private static string Localized(string prefix, string value)
    {
        var text = LanguageCatalog.Get(prefix + value);
        return text == prefix + value ? value : text;
    }
}
