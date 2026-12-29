using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    public void InsertLayer(ClipKind kind, Guid? targetId = null, double? at = null)
    {
        if (kind is not (ClipKind.Shape or ClipKind.Text or ClipKind.Adjustment))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        var isText = kind == ClipKind.Text;
        var label = UiLanguage.Get(kind == ClipKind.Adjustment ? "LayerAdjustment" : isText ? "LayerText" : "LayerShape");
        var clip = new Clip(Guid.NewGuid(), label, kind, Math.Max(0, at ?? Now), 5)
        {
            Text = isText ? new(label) { FontSize = Math.Max(1, Document.Height * .08) } : null,
            Shape = kind == ClipKind.Shape ? new() { Fill = 0xFF73D8C1 } : null,
            Box = kind == ClipKind.Adjustment ? null : isText ? new(Document.Width * .65, Document.Height * .2) : new(Document.Width * .25, Document.Height * .25)
        };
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
