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

    public Vector2? VectorChannel(TimelineRow row)
    {
        if (row.Effect is { } effect)
        {
            if (!effect.UsesGraph || !Guid.TryParseExact(row.Property, "N", out _))
            {
                if (effect.VectorParameters.TryGetValue(row.Property!, out var actual))
                {
                    return actual;
                }
                return row.DefaultVector ?? (row.Curve?.IsVector == true ? default(Vector2) : null);
            }
            var port = Graph(effect.GraphId) is { } asset ? Parameters(asset).FirstOrDefault(p => p.Id == row.Property) : null;
            return port?.Type == "Vector2"
                ? effect.VectorParameters.GetValueOrDefault(row.Property!, port.VectorDefaultValue ?? default) : null;
        }
        if (row.Property is "MaskOffset" or "ShadowOffset" && row.Clip is { } clip)
        {
            return LayerChannels.VectorValue(clip, row.Property);
        }
        return TransformChannels.IsVector(row.Property)
            ? TransformChannels.VectorValue(row.Clip?.Transform ?? row.Track.Transform, row.Property!) : null;
    }

    public void SetVectorChannel(TimelineRow row, Vector2 value, bool insert)
    {
        var property = row.Property!;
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
            if (!effect.UsesGraph || !Guid.TryParseExact(row.Property, "N", out _))
            {
                Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, e =>
                    e with { VectorParameters = new(e.VectorParameters) { [property] = value } }));
                return;
            }
            CommitProject(project => EffectInputs.SetVector(project, effect.Id, Guid.ParseExact(property, "N"),
                value, GraphPresets.All));
        }
        else if (row.Clip is { } clip)
        {
            Commit(s => TimelineProperties.ChangeClip(s, clip.Id, c => property is "MaskOffset" or "ShadowOffset"
                ? LayerChannels.With(c, property, value)
                : c with { Transform = TransformChannels.With(c.Transform, property, value) }));
        }
        else
        {
            Commit(s => TimelineProperties.ChangeTrack(s, row.Track.Id, t => t with
            {
                Transform = TransformChannels.With(t.Transform, property, value)
            }));
        }
    }

    private void SetVectorKey(TimelineRow row, double time, Vector2 value)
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

    private static AnimationCurve[] WithVectorKey(AnimationCurve[] curves, string property, double time, Vector2 value)
    {
        if (curves.FirstOrDefault(c => c.Property == property) is not { IsVector: true } original)
        {
            return TimelineProperties.SetKey(curves, property, time, new(time, value));
        }
        var split = original.InsertVectorKey(time);
        var key = split.KeyAt(time)!;
        var next = curves.Select(c => c == original ? split : c).ToArray();
        return TimelineProperties.SetKey(next, property, key.Time, key with { Vector = value });
    }
}
