using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private WeakReference<TextLayer>? textWithRemovedCues;

    internal bool HasRemovedCues(TextLayer text) =>
        textWithRemovedCues is not null && textWithRemovedCues.TryGetTarget(out var edited) && ReferenceEquals(edited, text);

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
        Commit(sequence => TimelineProperties.ChangeClip(sequence, id, old =>
        {
            if (old.Text is not { } text)
            {
                return old;
            }
            var next = TextStyles.Replace(text, content);
            textWithRemovedCues = next.Timing.Length < text.Timing.Length ? new(next) : null;
            return old with { Text = next };
        }));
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
