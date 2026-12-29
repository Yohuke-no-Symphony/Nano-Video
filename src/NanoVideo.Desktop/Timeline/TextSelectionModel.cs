using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TextSelectionModel(TimelineEditorViewModel editor, Guid? fixedClipId = null)
{
    public (Track Track, Clip Clip)[] Clips => editor.Sequence.Tracks.SelectMany(t => t.Clips
        .Where(c => c.Text is not null && (fixedClipId is { } id
            ? c.Id == id : editor.SelectedClips.Contains(c.Id) || editor.Selection.ClipId == c.Id))
        .Select(c => (t, c))).ToArray();

    public int Start { get; set; }
    public int End { get; set; }
    public bool Local => Start != End && Clips.Length == 1;

    public TextStyle Current()
    {
        var items = Clips;
        if (items.Length == 0)
        {
            return new();
        }
        var layer = TextStyles.Resolve(items[0].Clip.Text!, editor.Document.Resources);
        return TextStyles.Snapshot(Local ? TextStyles.At(layer, Math.Min(Start, End)) : layer);
    }

    public void Edit(Func<TextLayer, TextLayer> change)
    {
        var selected = Clips;
        if (selected.Length == 0)
        {
            return;
        }
        editor.Commit(sequence =>
        {
            foreach (var (_, clip) in selected)
            {
                sequence = TimelineProperties.ChangeClip(sequence, clip.Id, c => c with { Text = change(c.Text!) });
            }
            return sequence;
        });
    }

    public void Change(TextStyle style, params string[] fields)
    {
        var local = Local;
        Edit(layer => TextStyles.Change(layer, style, fields, local ? Start : 0, local ? End : 0));
    }
}
