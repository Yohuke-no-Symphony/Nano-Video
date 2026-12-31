using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectBuiltinEditor(Panel panel, Track track, Clip? clip, EffectInstance? effect, string componentType,
        Action<Panel, string, UiLabel> renderField, Action renderDefault)
    {
        var catalogue = InspectorVersion?.AvailableEditors.Inspectors;
        var active = catalogue?.HasRegistrations == true && trust.IsTrusted && InspectorVersion?.Success == true;
        if (!active && !host.Extensions.HasInspectors)
        {
            renderDefault();
            return;
        }
        var owner = clip?.Id ?? track.Id;
        var transform = clip?.Transform ?? track.Transform;
        var target = effect is null ? typeof(ClipTransform).FullName! : InspectorCatalog.Target(effect.Role);
        var parameters = effect is null ? TRANSFORM_FIELDS : ComponentCatalog.Get(effect.Role).Parameters;
        var values = new Dictionary<string, PropertyValue>();
        foreach (var field in parameters)
        {
            if (effect is not null)
            {
                values[field.Key] = field.Default.Count == 2
                    ? new(effect.VectorParameters.GetValueOrDefault(field.Key, field.Default.Vector))
                    : new(effect.Parameters.GetValueOrDefault(field.Key, field.Default.Scalar));
            }
            else
            {
                values[field.Key] = TransformChannels.IsVector(field.Key)
                    ? new(TransformChannels.VectorValue(transform, field.Key)) : new(TransformChannels.Value(transform, field.Key));
            }
        }
        var binding = InspectorBinding.ForBuiltin(target, owner, effect?.Id ?? owner, parameters, values, UiLanguage.Get);
        if (!host.Extensions.Handles(binding) && (!active || catalogue!.Editor(target) is null &&
            !binding.Fields.Any(port => catalogue.Drawer(target, port) is not null)))
        {
            renderDefault();
            return;
        }
        InspectBoundFields(panel, binding, null, [], (container, field, _) =>
            renderField(container, field.Id, field.Name), (_, result) =>
        {
            SequenceEditor.Commit(sequence =>
            {
                if (effect is not null)
                {
                    return TimelineProperties.ChangeEffect(sequence, effect.Id, current =>
                    {
                        if (current.Role.ToString() != componentType)
                        {
                            throw new InvalidOperationException(UiLanguage.Get("InspectorResultInvalid"));
                        }
                        var updated = current with
                        {
                            Parameters = new(current.Parameters), VectorParameters = new(current.VectorParameters)
                        };
                        foreach (var (field, change) in result.Changes)
                        {
                            var value = change.Number!.Value;
                            if (value.Count == 2)
                            {
                                updated.VectorParameters[field] = value.Vector;
                            }
                            else
                            {
                                updated.Parameters[field] = value.Scalar;
                            }
                        }
                        return updated;
                    });
                }
                ClipTransform Apply(ClipTransform current)
                {
                    foreach (var (field, change) in result.Changes)
                    {
                        var value = change.Number!.Value;
                        current = value.Count == 2 ? TransformChannels.With(current, field, value.Vector) :
                            TransformChannels.With(current, field, value.Scalar);
                    }
                    return current;
                }
                return clip is null ? TimelineProperties.ChangeTrack(sequence, track.Id,
                    item => item with { Transform = Apply(item.Transform) }) : TimelineProperties.ChangeClip(sequence, clip.Id,
                    item => item with { Transform = Apply(item.Transform) });
            });
        });
    }

    private static readonly ComponentParameter[] TRANSFORM_FIELDS = TransformChannels.Properties.Select(key =>
    {
        var defaults = new ClipTransform();
        var initial = TransformChannels.IsVector(key)
            ? new PropertyValue(TransformChannels.VectorValue(defaults, key)) : new PropertyValue(TransformChannels.Value(defaults, key));
        return key == nameof(ClipTransform.Opacity) ? new ComponentParameter(key, "Channel" + key, initial, 0, 1) :
            new ComponentParameter(key, "Channel" + key, initial);
    }).ToArray();
}
