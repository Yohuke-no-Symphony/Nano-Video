using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private KeyframeSample[] copiedKeys = [];
    private TimelineSelection[] copiedChannels = [];
    private string? keyMoveError;

    public bool HasCopiedKeys => copiedKeys.Length > 0;

    internal static AnimationCurve? SelectedCurve(TimelineSequence sequence, TimelineSelection item)
    {
        var track = sequence.Tracks.FirstOrDefault(t => t.Id == item.TrackId);
        if (track is null)
        {
            return null;
        }
        var curves = item.EffectId.HasValue ? TimelineProperties.Instances(track)
            .FirstOrDefault(effect => effect.Id == item.EffectId)?.Curves :
            item.ClipId.HasValue ? track.Clips.FirstOrDefault(c => c.Id == item.ClipId)?.Curves : track.Curves;
        return curves?.FirstOrDefault(curve => curve.Property == item.Property);
    }

    private void CopySelectedKeys()
    {
        var selected = selectedKeys.ToArray();
        try
        {
            copiedKeys = KeyframeBatch.Copy(Sequence, selected.Select(item => item.Address), End);
            copiedChannels = selected;
            copied = [];
            copiedBoard = null;
            copiedTransitions = [];
        }
        catch (InvalidOperationException error)
        {
            EditRejected?.Invoke(error.Message);
        }
    }

    private void PasteKeys(double position)
    {
        var before = Sequence;
        KeyframeAddress[] keys = [];
        Commit(sequence => KeyframeBatch.Paste(sequence, copiedKeys, position, End, out keys));
        if (before != Sequence)
        {
            SelectMany(copiedChannels.Zip(keys, (item, key) => item with { KeyTime = key.LocalTime }), true, false);
        }
    }

    public TimelineSequence? MoveSelectedKeys(TimelineSequence source, TimelineSelection anchor, double delta,
        Keyframe replacement, bool preview)
    {
        keyMoveError = null;
        if (Sequence != source || !selectedKeys.Contains(anchor))
        {
            return null;
        }
        var selection = selectedKeys.OrderBy(item => item == anchor).ToArray();
        try
        {
            var next = selection.Length > 1
                ? KeyframeBatch.Move(source, selection.Select(item => item.Address), delta, End)
                : KeyframeBatch.Edit(source, new Dictionary<KeyframeAddress, Keyframe?>
                {
                    [anchor.Address] = replacement
                }, End);
            if (preview)
            {
                PreviewRequested?.Invoke(document with { Sequence = next });
            }
            else if (next != Sequence)
            {
                Commit(_ => next);
                if (Sequence != source)
                {
                    SelectMany(selection.Select(item => item with { KeyTime = item.KeyTime + delta }), true, false);
                }
            }
            return next;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            if (preview)
            {
                keyMoveError = error.Message;
            }
            else
            {
                EditRejected?.Invoke(error.Message);
            }
            return null;
        }
    }

    internal void ReportRejectedKeyMove()
    {
        // A rejected drag skips the final edit. Report only its last preview, on release.
        if (keyMoveError is { } message)
        {
            keyMoveError = null;
            EditRejected?.Invoke(message);
        }
    }
}
