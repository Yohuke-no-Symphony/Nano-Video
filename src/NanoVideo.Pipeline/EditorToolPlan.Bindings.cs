using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

internal sealed partial class EditorToolPlan
{
    private static TimelineSequence Bind(ProjectDocument document, EditorChangeSet changes)
    {
        var sequence = document.Sequence;
        var curves = changes.AddClips.SelectMany(add => add.Clip.Curves,
            (add, curve) => (Target: new PropertyReference(add.Clip.Id, curve.Property), Curve: curve)).ToArray();
        var requested = curves.Select(item => item.Target)
            .Concat(changes.Bindings.Select(binding => binding.Target))
            .Concat(changes.Bindings.Select(binding => binding.Driver.Source).OfType<PropertyReference>())
            .Distinct().Select(address => new CompositionAddress(address)).ToArray();
        if (requested.Length == 0)
        {
            return sequence;
        }
        // Expose only animated and driven properties recognized by the current layer's inspector. Declaring a curve cannot make an unknown key a valid target.
        var fields = CompositionProperties.Fields(document, filter: requested).ToDictionary(field => field.Address.Target);
        var animated = new HashSet<PropertyReference>();
        foreach (var (target, curve) in curves)
        {
            if (!animated.Add(target) || fields.GetValueOrDefault(target) is not { Animatable: true, Value: { } value })
            {
                throw Invalid(target);
            }
            var previous = double.NegativeInfinity;
            foreach (var key in curve.Keys)
            {
                if (key.Channels != value.Count || key.Time < 0 || key.Time <= previous)
                {
                    throw new InvalidDataException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
                }
                previous = key.Time;
            }
        }
        if (changes.Bindings.Length == 0)
        {
            return sequence;
        }
        var scripts = new Dictionary<Guid, ScriptAnalysis>();
        foreach (var (target, driver) in changes.Bindings)
        {
            if (sequence.Blackboard.Bound(target) is not null)
            {
                throw Invalid(target);
            }
            var width = Width(target);
            if (driver.Operation == DriverOperation.Clamp)
            {
                if (driver.Source.HasValue || driver.ControllerId.HasValue ||
                    !Fits(driver.Minimum.Count, width) || !Fits(driver.Maximum.Count, width))
                {
                    throw Invalid(target);
                }
                for (var i = 0; i < width; i++)
                {
                    if (driver.Minimum[driver.Minimum.Count == 1 ? 0 : i] > driver.Maximum[driver.Maximum.Count == 1 ? 0 : i])
                    {
                        throw Invalid(target);
                    }
                }
                continue;
            }
            var count = driver.Source is { } source ? Width(source) : driver.ControllerId is { } controller
                ? ControllerWidth(document, controller, driver, scripts) : driver.Value.Count;
            if (driver.Channel is { } channel)
            {
                if (channel >= count)
                {
                    throw Invalid(target);
                }
                count = 1;
            }
            if (!Fits(count, width) || driver.Mapping is { } map &&
                (!Fits(map.OutputMin.Count, width) || !Fits(map.OutputMax.Count, width)))
            {
                throw Invalid(target);
            }
        }
        var existing = sequence.Tracks.ToDictionary(track => track.Id);
        var byOwner = changes.Bindings.ToLookup(binding => binding.Target.ObjectId);
        return ClipBindings.MapOwners(sequence,
            effect => byOwner.Contains(effect.Id) ? effect with { Drivers = Append(effect.Id, effect.Drivers) } : effect,
            clip => byOwner.Contains(clip.Id) ? clip with { Drivers = Append(clip.Id, clip.Drivers) } : clip,
            track =>
            {
                if (track != existing[track.Id] || byOwner.Contains(track.Id))
                {
                    RequireEditable(sequence, track);
                }
                return byOwner.Contains(track.Id) ? track with { Drivers = Append(track.Id, track.Drivers) } : track;
            });

        int Width(PropertyReference address) =>
            fields.GetValueOrDefault(address) is { Drivable: true, Value: { IsValid: true } value }
                ? value.Count : throw Invalid(address);

        static bool Fits(int count, int width) => count == 1 || count == width;

        Dictionary<string, PropertyDriver[]> Append(Guid owner, Dictionary<string, PropertyDriver[]> current)
        {
            var next = new Dictionary<string, PropertyDriver[]>(current);
            foreach (var group in byOwner[owner].GroupBy(binding => binding.Target.Property))
            {
                next[group.Key] = [.. current.GetValueOrDefault(group.Key, []), .. group.Select(binding => binding.Driver)];
            }
            return next;
        }
    }

    private static int ControllerWidth(ProjectDocument document, Guid id, PropertyDriver driver,
        Dictionary<Guid, ScriptAnalysis> scripts)
    {
        if (document.Sequence.Controllers.FirstOrDefault(controller => controller.Id == id) is { } music)
        {
            if (!music.IsValid || !MusicRequest.TryCreate(driver, out _) ||
                music.TrackId is { } track && !document.Sequence.Tracks.Any(candidate => candidate.Id == track) ||
                music.AssetId is { } asset && !document.Assets.Any(candidate =>
                    candidate.Id == asset && candidate.Kind is AssetKind.Audio or AssetKind.Video or AssetKind.Midi))
            {
                throw Invalid(id);
            }
            return 1;
        }
        var component = ProjectReferences.Components(document.Sequence).FirstOrDefault(item => item.Id == id);
        if (component is null || !component.Enabled)
        {
            throw Invalid(id);
        }
        if (!scripts.TryGetValue(component.ScriptId, out var schema))
        {
            var script = document.Scripts.FirstOrDefault(item => item.Id == component.ScriptId && !item.Missing);
            if (script is null)
            {
                throw Invalid(component.ScriptId);
            }
            schema = ScriptLanguage.Analyze(script.Source);
            scripts.Add(script.Id, schema);
        }
        var output = schema.Ports.FirstOrDefault(port => port.IsOutput && port.Id == driver.Output);
        return schema.IsComponent ? output?.Type switch
        {
            "Number" => 1,
            "Vector2" => 2,
            "Color" => 4,
            _ => throw Invalid(driver.Output)
        } : throw Invalid(component.ScriptId);
    }
}
