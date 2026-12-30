using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

/// <summary>Building from scratch and extracting from layers produce the same graph file. Only linking replaces the original layer's steps.</summary>
public sealed record LayerEffectPlan(ProjectDocument Original, GraphAsset Asset, EffectInstance Instance, Clip Source,
    LayerEffectSelection Selection)
{
    public ProjectDocument Apply(bool associate)
    {
        var existing = Original.Graphs.Any(graph => graph.Id == Asset.Id);
        var graphs = existing ? Original.Graphs.Select(graph => graph.Id == Asset.Id ? Asset : graph).ToArray() :
            [.. Original.Graphs, Asset];
        var result = Original with { Graphs = graphs };
        if (!associate)
        {
            return result;
        }
        EnsureIsolated();
        var sequence = TimelineProperties.ChangeClip(result.Sequence, Source.Id, clip =>
        {
            if (clip != Source || clip.EffectsLink.HasValue || clip.AnimationLink.HasValue)
            {
                throw new InvalidOperationException(LanguageCatalog.Format("EffectCannotReplace", clip.Name));
            }
            var first = Array.FindIndex(clip.Effects, effect => Selection.Effects.Contains(effect.Id));
            var effects = clip.Effects.Where(effect => !Selection.Effects.Contains(effect.Id)).ToList();
            effects.Insert(first < 0 ? effects.Count : first, Instance);
            return clip with
            {
                Components = Selection.Components.Length == 0 ? clip.Components :
                    clip.Components.Where(component => !Selection.Components.Contains(component.Id)).ToArray(),
                Drivers = Selection.Drivers.Length == 0 ? clip.Drivers :
                    clip.Drivers.Where(pair => !Selection.Drivers.Contains(pair.Key)).ToDictionary(),
                Curves = Selection.Curves.Length == 0 ? clip.Curves :
                    clip.Curves.Where(curve => !Selection.Curves.Contains(curve.Property)).ToArray(),
                Effects = [.. effects]
            };
        });
        var edited = result with { Sequence = sequence };
        var linked = ClipLinks.Propagate(Original, edited);
        if (linked.Sequence != edited.Sequence || !linked.Timelines.SequenceEqual(edited.Timelines))
        {
            throw new InvalidOperationException(LanguageCatalog.Format("EffectCannotReplace", Source.Name));
        }
        PropertyFrame.Validate(LayerEffectRuntime.Expand(edited).Sequence);
        return edited;
    }

    private void EnsureIsolated()
    {
        var internalIds = Selection.Components.Concat(Selection.Effects).ToHashSet();
        var moved = Source.Drivers.Where(pair => Selection.Drivers.Contains(pair.Key)).SelectMany(pair => pair.Value)
            .Concat(Source.Effects.Where(item => internalIds.Contains(item.Id)).SelectMany(item => item.Drivers.Values)
                .SelectMany(items => items))
            .Concat(Source.Components.Where(item => internalIds.Contains(item.Id)).SelectMany(item => item.Music.Values))
            .Select(driver => driver.Id).ToHashSet();
        bool Uses(Guid? id) => id.HasValue && internalIds.Contains(id.Value);
        bool Reads(PropertyDriver driver) => Uses(driver.ControllerId) || Uses(driver.Source?.ObjectId);
        void Conflict(string path) => throw new InvalidOperationException(
            LanguageCatalog.Format("LayerEffectInUse", Source.Name, path));

        var sequence = Original.Sequence;
        foreach (var driver in ProjectReferences.Drivers(sequence).Where(item => !moved.Contains(item.Id) && Reads(item)))
        {
            Conflict(driver.Source?.Property ?? driver.Output);
        }
        foreach (var component in ProjectReferences.Components(sequence).Where(item => !Uses(item.Id)))
        {
            if (component.Objects.Values.Any(id => Uses(id)) || component.Music.Values.Any(Reads))
            {
                Conflict(Original.Scripts.FirstOrDefault(script => script.Id == component.ScriptId)?.Label ??
                    component.ScriptId.ToString("N"));
            }
        }
        foreach (var clip in sequence.Tracks.SelectMany(track => track.Clips))
        {
            if (Uses(clip.QueueSourceId) || clip.Effects.Where(item => !Uses(item.Id))
                .Any(item => item.BindingSources().Any(id => Uses(id))))
            {
                Conflict(clip.Name);
            }
        }

        var sources = Original.Timelines.ToDictionary(item => item.Id, item => item.Sequence);
        sources[Original.TimelineId] = sequence;
        bool TargetsSource(Guid? timeline, CompositionAddress address)
        {
            foreach (var id in address.InstancePath)
            {
                if (timeline == null || !sources.TryGetValue(timeline.Value, out var source))
                {
                    return false;
                }
                timeline = source.Tracks.SelectMany(track => track.Clips).FirstOrDefault(item => item.Id == id)?.CompositionId;
            }
            return timeline == Original.TimelineId;
        }
        foreach (var (timeline, owner) in sources)
        {
            foreach (var parameter in owner.Parameters.Where(item => Uses(item.Address.Target.ObjectId) &&
                TargetsSource(timeline, item.Address)))
            {
                Conflict(parameter.Name);
            }
            foreach (var clip in owner.Tracks.SelectMany(track => track.Clips).Where(clip => clip.CompositionId.HasValue))
            {
                foreach (var edit in clip.PropertyOverrides.Where(item => TargetsSource(clip.CompositionId, item.Address)))
                {
                    var address = edit.Address.Target;
                    if (Uses(address.ObjectId) || (edit.Drivers ?? edit.EditedDrivers.Concat(edit.LocalDrivers)).Any(Reads) ||
                        address.ObjectId == Source.Id && (edit.HasDrivers && Selection.Drivers.Contains(address.Property) ||
                            edit.Keys != null && Selection.Curves.Contains(address.Property)))
                    {
                        Conflict($"{clip.Name} / {address.Property}");
                    }
                }
            }
        }
    }
}
