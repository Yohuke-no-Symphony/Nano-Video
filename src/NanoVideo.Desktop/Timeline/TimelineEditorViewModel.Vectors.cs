using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private bool previewingField;
    public event Action? FieldPreviewChanged;
    public TimelineSequence? FieldPreview
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                FieldPreviewChanged?.Invoke();
            }
        }
    }

    // The same edit builds both the transient frame and the final undoable document.
    public void PreviewField(Action edit)
    {
        previewingField = true;
        try
        {
            edit();
        }
        finally
        {
            previewingField = false;
        }
    }

    public PropertyValue? VectorChannel(TimelineRow row)
    {
        if (row.Input is { } input)
        {
            return input.Value is { Count: > 1 } initial ? initial : null;
        }
        if (row.Effect is { } effect)
        {
            var property = row.Property!;
            if (!TryGraphInput(effect, property, out _))
            {
                if (effect.VectorParameters.TryGetValue(property, out var actual))
                {
                    return actual;
                }
                if (effect.ExtendedParameters?.GetValueOrDefault(property) is { Count: 3 } extended)
                {
                    return extended;
                }
                return row.DefaultVector ?? (row.Curve?.IsVector == true ? row.Curve.Keys[0].NumericValue : null);
            }
            var port = Graph(effect.GraphId) is { } asset ? Parameters(asset).FirstOrDefault(p => p.Id == property) : null;
            return port?.Type switch
            {
                "Vector2" => new PropertyValue(effect.VectorParameters.GetValueOrDefault(property, port.VectorDefaultValue ?? default)),
                "Vector3" when port.ExtendedDefaultValue is { Count: 3 } initial =>
                    effect.ExtendedParameters?.GetValueOrDefault(property, initial) ?? initial,
                _ => null
            };
        }
        if (LayerChannels.IsVector(row.Property) && row.Clip is { } clip)
        {
            return RigValue(clip, row.Property!) ?? LayerChannels.VectorValue(clip, row.Property!, Document);
        }
        return TransformChannels.IsVector(row.Property)
            ? new PropertyValue(TransformChannels.VectorValue(row.Clip?.Transform ?? row.Track.Transform, row.Property!)) : null;
    }

    public void SetVectorChannel(TimelineRow row, PropertyValue value, bool insert)
    {
        var property = row.Property!;
        if (!value.IsValid || VectorChannel(row)?.Count != value.Count)
        {
            throw new ArgumentException(nameof(value));
        }
        if (row.Effect is null && property == LayerChannels.LAYOUT_SIZE)
        {
            value = new(Math.Max(1, value.X), Math.Max(1, value.Y));
        }
        var time = Math.Clamp(Now - row.Start, 0, row.Duration(End));
        if (insert || row.Curve is not null)
        {
            if (!previewingField)
            {
                RevealChannel(row);
            }
            SetVectorKey(row, time, value);
        }
        else if (row.Effect is { } effect)
        {
            if (!TryGraphInput(effect, property, out var inputId))
            {
                Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, e => value.Count == 2
                    ? e with { VectorParameters = new(e.VectorParameters) { [property] = value.Vector } }
                    : e with { ExtendedParameters = new(e.ExtendedParameters ?? []) { [property] = value } }));
                return;
            }
            CommitProject(project => EffectInputs.SetValue(project, effect.Id, inputId, value, GraphPresets.All));
        }
        else if (row.Input?.Variable is { } variable)
        {
            Commit(s => TimelineBlackboardEditor.SetInput(Document with { Sequence = s }, row.HostId, variable.Id, new() { Value = value }));
        }
        else if (row.Clip is { } clip)
        {
            Commit(s => TimelineProperties.ChangeClip(s, clip.Id, c => LayerChannels.IsVector(property)
                ? LayerChannels.With(c, property, value.Vector)
                : c with { Transform = TransformChannels.With(c.Transform, property, value.Vector) }));
        }
        else
        {
            Commit(s => TimelineProperties.ChangeTrack(s, row.Track.Id, t => t with
            {
                Transform = TransformChannels.With(t.Transform, property, value.Vector)
            }));
        }
    }

    private void SetVectorKey(TimelineRow row, double time, PropertyValue value)
    {
        AnimationCurve[] Update(AnimationCurve[] curves) => WithVectorKey(curves, row.Property!, time, value);
        Commit(s => row.Effect is { } effect
            ? TimelineProperties.ChangeEffect(s, effect.Id, e => e with { Curves = Update(e.Curves) })
            : row.Clip is { } clip
                ? TimelineProperties.ChangeClip(s, clip.Id, c => c with { Curves = Update(c.Curves) })
                : TimelineProperties.ChangeTrack(s, row.Track.Id, t => t with { Curves = Update(t.Curves) }));
        if (!previewingField)
        {
            Select(row.Selection with { KeyTime = time });
        }
    }

    private static AnimationCurve[] WithVectorKey(AnimationCurve[] curves, string property, double time, PropertyValue value) =>
        TimelineProperties.SetNumericKey(curves, property, time, value);
}
