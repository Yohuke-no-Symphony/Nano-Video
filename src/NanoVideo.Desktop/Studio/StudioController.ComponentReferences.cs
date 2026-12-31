using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private AssetReferenceBinding ComponentReference(ProjectDocument document, Track track, Clip? clip,
        ScriptComponent component)
    {
        var field = new AssetReferenceField(component.Id, nameof(ScriptComponent.ScriptId), ["Script"], component.ScriptId, false)
        {
            Locked = TimelineProperties.IsLocked(document.Sequence, track)
        };
        return new(field, value =>
        {
            if (value is not { } id || currentVersion?.Matches(document.Scripts) != true)
            {
                throw new InvalidOperationException(UiLanguage.Get("ScriptComponentMissing"));
            }
            var previous = ComponentDescriptor(component.ScriptId);
            var next = ComponentDescriptor(id);
            if (!CompatiblePorts(previous.Ports, next.Ports))
            {
                throw new InvalidOperationException(UiLanguage.Get("InspectorPortsMismatch"));
            }
            foreach (var port in next.ExpandInputs(component).Where(port => port.ComponentDefault.HasValue))
            {
                if (component.Parameters.TryGetValue(port.Id, out var parameter))
                {
                    ValidateValue(port, parameter);
                }
                foreach (var key in component.Curves.Where(curve => curve.Property == port.Id).SelectMany(curve => curve.Keys))
                {
                    ValidateValue(port, key.NumericValue);
                }
            }
            return document with
            {
                Sequence = ScriptRules.Rebind(document.Sequence, clip?.Id ?? track.Id,
                    component.Id, component.ScriptId, id)
            };
        });
    }

    private static bool CompatiblePorts(ScriptPort[] previous, ScriptPort[] next) =>
        previous.Length == next.Length && previous.All(port =>
            next.Any(candidate => candidate.Id == port.Id && candidate.IsOutput == port.IsOutput &&
                candidate.Type == port.Type && candidate.ObjectKind == port.ObjectKind &&
                (candidate.Type != "Enum" || port.Choices!.All(candidate.Choices!.Contains)) &&
                (candidate.Children is null ? port.Children is null :
                    port.Children is not null && CompatiblePorts(port.Children, candidate.Children))));

    private static AssetReferenceField ComponentObjectField(ScriptComponent component, ScriptPort port, bool locked)
    {
        var source = ComponentObjects.SourceKind(port.ObjectKind);
        string[] types = port.ObjectKind switch
        {
            ComponentObjectKind.Any => ["Track", "Clip", "Image", "Video", "Audio", "Midi", "Material", "TextStyle", "Font",
                "Include", "File", "TextAsset", "DataAsset", "Rig", "RigPose", "RigAnimation", "RigAnimator"],
            ComponentObjectKind.Texture => InputTypes(AssetKind.Image),
            ComponentObjectKind.TextTrack => ["Track"],
            ComponentObjectKind.TextClip => ["Clip"],
            ComponentObjectKind.TextTiming => ["Track", "Clip"],
            ComponentObjectKind.Audio => InputTypes(AssetKind.Audio),
            _ when source.HasValue => InputTypes(source.Value),
            _ => [port.ObjectKind.ToString()]
        };
        return new(component.Id, "Objects." + port.Id, types, component.Objects.TryGetValue(port.Id, out var id) ? id : null, true)
        {
            Locked = locked, RequiresAudio = port.ObjectKind == ComponentObjectKind.Audio || source == AssetKind.Audio,
            TimelineSourceKind = source, ObjectKind = port.ObjectKind
        };
    }

    private AssetReferenceBinding ComponentObjectReference(ProjectDocument document, Track track, Clip? clip,
        ScriptComponent component, string field)
    {
        var schema = ComponentDescriptor(component.ScriptId);
        var port = schema.ExpandInputs(component).SingleOrDefault(input => input.Type == "Object" && field == "Objects." + input.Id)
            ?? throw ReferenceChanged();
        var target = ComponentObjectField(component, port, TimelineProperties.IsLocked(document.Sequence, track));
        return new(target, value =>
        {
            var objects = new Dictionary<string, Guid>(component.Objects);
            if (value is { } id)
            {
                if (!ComponentObjects.Accepts(port.ObjectKind, document, id))
                {
                    throw new InvalidOperationException(UiLanguage.Format("ScriptObjectTypeMismatch", port.Name));
                }
                objects[port.Id] = id;
            }
            else
            {
                objects.Remove(port.Id);
            }
            return document with
            {
                Sequence = ComponentEdits.Change(document.Sequence, clip?.Id ?? track.Id,
                    component.Id, current => current with { Objects = objects })
            };
        });
    }

    private static void ValidateValue(ScriptPort port, PropertyValue value)
    {
        if (!value.IsValid || value.Count != port.ComponentDefault?.Count ||
            Enumerable.Range(0, value.Count).Any(i => value[i] < port.Minimum || value[i] > port.Maximum))
        {
            throw new InvalidOperationException(UiLanguage.Format("ComponentInvalid", port.Name));
        }
    }
}
