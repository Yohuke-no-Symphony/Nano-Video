using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    public void InsertLayer(ClipKind kind, Guid? targetId = null, double? at = null)
    {
        if (kind is not (ClipKind.Shape or ClipKind.Text or ClipKind.Adjustment or ClipKind.Empty))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        var label = UiLanguage.Get(kind switch
        {
            ClipKind.Empty => "LayerEmpty",
            ClipKind.Text => "LayerText",
            ClipKind.Adjustment => "LayerAdjustment",
            _ => "LayerShape"
        });
        var clip = LayerClips.Create(Document, kind, label, Math.Max(0, at ?? Now), 5);
        var id = targetId ?? Guid.NewGuid();
        Commit(sequence =>
        {
            if (targetId is null)
            {
                var track = new Track(id, label, TrackKind.Standard);
                sequence = sequence with { Tracks = [track, .. sequence.Tracks] };
            }
            return TimelineEdit.Insert(sequence, id, clip, Ripple, Overwrite);
        });
        if (Sequence.Tracks.Any(t => t.Id == id && t.Clips.Any(c => c.Id == clip.Id)))
        {
            Select(new(id, clip.Id));
        }
    }

    public void ChangeText(Guid id, string content)
    {
        Commit(sequence => TimelineProperties.ChangeClip(sequence, id, old => old.Text is { } text
            ? old with { Text = TextStyles.Replace(text, content) } : old));
    }

    public void ChangePoints(Guid id, bool mask, BezierPoint[] points, bool previewOnly = false)
    {
        Commit(sequence => TimelineProperties.ChangeClip(sequence, id, old =>
        {
            if (mask && old.Mask is { } matte)
            {
                return old with { Mask = matte with { Points = points } };
            }
            return old.Shape is { } shape ? old with { Shape = shape with { Points = points } } : old;
        }), previewOnly);
    }
}
