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
    public TextTimingViewport Timing { get; } = new();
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

    public (TextStyle Style, HashSet<string> Mixed, HashSet<string> Fields) ReadSelection(TextLayer resolved)
    {
        if (Start == End || resolved.Runs.Length == 0)
        {
            return (TextStyles.Snapshot(resolved), [], []);
        }
        var start = Math.Min(Start, End);
        var end = Math.Max(Start, End);
        var runs = resolved.Runs.Select((run, index) => (run, index))
            .Where(item => item.run.Start < end && item.run.End > start).ToArray();
        var fields = runs.SelectMany(item => item.run.Fields).Where(TextStyles.CharacterField).ToHashSet();
        var first = TextStyles.Snapshot(TextStyles.At(resolved, start));
        // A style can only change at a run boundary. Preserve the precedence of overlapping overrides.
        IEnumerable<TextStyle> Styles()
        {
            yield return first;
            var active = new SortedDictionary<int, TextStyleOverride>();
            foreach (var (run, index) in runs)
            {
                if (run.Start <= start)
                {
                    active[index] = run;
                }
            }
            var boundaries = runs.SelectMany(item => new[] { (Offset: item.run.Start, item.index), (Offset: item.run.End, item.index) })
                .Where(point => point.Offset > start && point.Offset < end).GroupBy(point => point.Offset).OrderBy(group => group.Key);
            foreach (var boundary in boundaries)
            {
                foreach (var (_, index) in boundary)
                {
                    var run = resolved.Runs[index];
                    if (run.Start == boundary.Key)
                    {
                        active[index] = run;
                    }
                    else
                    {
                        active.Remove(index);
                    }
                }
                yield return TextStyles.At(resolved with { Runs = [.. active.Values] }, boundary.Key);
            }
        }
        return (first, TextStyles.MixedFields(Styles()), fields);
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
                var next = change(clip.Text!);
                if (next != clip.Text)
                {
                    sequence = TimelineProperties.ChangeClip(sequence, clip.Id, c => c with { Text = next });
                }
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
