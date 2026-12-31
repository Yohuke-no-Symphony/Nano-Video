using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    internal bool TryGraphInput(EffectInstance effect, string? key, out Guid inputId)
    {
        if (!Guid.TryParseExact(key, "N", out inputId) || !effect.UsesGraph)
        {
            return false;
        }
        // Particle graphs and material instances share a parameter dictionary. A valid HLSL name may be 32 hex digits.
        if (effect.Material is null)
        {
            return true;
        }
        var id = inputId;
        return Graph(effect.GraphId) is { } graph && id.ToString("N") == key &&
            GraphBlackboard.Inputs(graph.Graph).Any(node => node.Id == id);
    }

    public void RevealChannel(TimelineRow row)
    {
        foreach (var track in Sequence.Hierarchy(row.Track))
        {
            closedGroups.Remove(track.Id);
        }
        if (row.Track.Kind != TrackKind.Group)
        {
            expanded.Add(row.Track.Id);
        }
        if (row.Input is not null)
        {
            inputChannels.Add((Document.TimelineId, row.HostId));
        }
        else if (row.Effect is null && row.Clip is null)
        {
            trackChannels.Add(row.Track.Id);
        }
        else
        {
            expanded.Add(row.Effect?.Id ?? row.HostId);
        }
        Rebuild();
    }

    public void SetChannel(TimelineRow row, double value, bool insert)
    {
        var time = Math.Clamp(Now - row.Start, 0, row.Duration(End));
        if (insert || row.Curve is not null)
        {
            var old = row.Curve?.KeyAt(time);
            if (!previewingField)
            {
                RevealChannel(row);
            }
            EditKey(row, time, old is null ? new(time, value) : old with { Value = value });
            return;
        }
        var property = row.Property!;
        if (row.Input?.Variable is { } variable)
        {
            Commit(s => TimelineBlackboardEditor.SetInput(Document with { Sequence = s }, row.HostId, variable.Id, new() { Value = value }));
            return;
        }
        if (row.Effect is { } effect)
        {
            if (!TryGraphInput(effect, property, out var inputId))
            {
                Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, e =>
                    e with { Parameters = new(e.Parameters) { [property] = value } }));
                return;
            }
            CommitProject(project => EffectInputs.SetNumber(project, effect.Id, inputId, value, GraphPresets.All));
            return;
        }
        if (row.Clip is { } clip)
        {
            Commit(s => TimelineProperties.ChangeClip(s, clip.Id, c => property switch
            {
                nameof(Clip.Volume) => c with { Volume = value },
                _ when LayerChannels.Supports(property) => LayerChannels.With(c, property, value),
                _ => c with { Transform = TransformChannels.With(c.Transform, property, value) }
            }));
            return;
        }
        Commit(s => TimelineProperties.ChangeTrack(s, row.Track.Id, t => property == nameof(Track.Volume)
            ? t with { Volume = value } : t with { Transform = TransformChannels.With(t.Transform, property, value) }));
    }

    public void BindInput(Guid effectId, Guid inputId, Guid? source) =>
        CommitProject(project => EffectInputs.Bind(project, effectId, inputId, source, GraphPresets.All));

    public void ResetInput(Guid effectId, Guid inputId)
    {
        if (Selection.EffectId == effectId && Selection.Property == inputId.ToString("N"))
        {
            Select(Selection with { Property = null, KeyTime = null });
        }
        CommitProject(project => EffectInputs.Reset(project, effectId, inputId, GraphPresets.All));
    }

    public void Transform(Track track, Clip? clip, ClipTransform before, ClipTransform after, VideoTime time,
        bool previewOnly = false)
    {
        var properties = clip?.Transform ?? track.Transform;
        var curves = clip?.Curves ?? track.Curves;
        foreach (var property in TransformChannels.Properties)
        {
            if (TransformChannels.IsVector(property))
            {
                var vector = TransformChannels.VectorValue(after, property);
                if (TransformChannels.VectorValue(before, property) != vector)
                {
                    vector = HandValue(track, clip, property, vector).Vector;
                    if (curves.Any(c => c.Property == property))
                    {
                        curves = WithVectorKey(curves, property, time, vector);
                    }
                    else
                    {
                        properties = TransformChannels.With(properties, property, vector);
                    }
                }
                continue;
            }
            var number = TransformChannels.Value(after, property);
            if (TransformChannels.Value(before, property) == number)
            {
                continue;
            }
            number = HandValue(track, clip, property, number).Scalar;
            if (curves.FirstOrDefault(c => c.Property == property) is { } curve)
            {
                var key = curve.KeyAt(time) ?? new(time, number);
                curves = TimelineProperties.SetKey(curves, property, time, key with { Value = number });
            }
            else
            {
                properties = TransformChannels.With(properties, property, number);
            }
        }
        Commit(s => clip is null
            ? TimelineProperties.ChangeTrack(s, track.Id, t => t with { Transform = properties, Curves = curves })
            : TimelineProperties.ChangeClip(s, clip.Id, c => c with { Transform = properties, Curves = curves }), previewOnly);
    }
}
