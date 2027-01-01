using Avalonia;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    private static IBrush SelectionFill => WorkbenchTheme.Brush("WorkbenchRange");
    private Rect? selectionBox;
    private bool extendSelection;
    private double pressOffset;

    private bool IsSelecting => gesture is TimelineGesture.SelectClips or TimelineGesture.SelectKeys;

    // The anchor stays in content coordinates while auto-scrolling changes the visible rows.
    private Rect SelectionBounds(Point point) => new Rect(
        new Point(Pixel(pressTime), pressed.Y + pressOffset),
        new Point(Pixel(At(point)), point.Y + offset)).Normalize();

    private void FinishSelection(Point point)
    {
        if (selectionBox is null && ((Vector)(point - pressed)).Length < 3)
        {
            editor.ClearSelection(origin?.Track.Id);
            return;
        }
        var keys = gesture == TimelineGesture.SelectKeys;
        editor.SelectMany(Hits(SelectionBounds(point), keys), keys, extendSelection);
    }

    private IEnumerable<TimelineSelection> Hits(Rect box, bool keys)
    {
        var start = At(box.TopLeft);
        var end = At(box.BottomRight);
        var rows = editor.Rows;
        for (var i = editor.RowAt(box.Top); i < rows.Count && rows[i].Top <= box.Bottom; i++)
        {
            var row = rows[i];
            if (keys && row.Property is not null && row.Curve is { } curve)
            {
                var metrics = TimelineDrawing.Metrics(curve);
                var (min, span) = metrics.Values;
                var origin = row.Start;
                var duration = row.Duration(editor.End);
                var left = start - 4 * Units;
                var right = end + 4 * Units;
                var (first, limit) = TimelineDrawing.KeyWindow(curve.Keys, left, right, key => key.Time + origin, metrics.Ordered);
                for (var j = first; j < limit; j++)
                {
                    var key = curve.Keys[j];
                    var time = key.Time + origin;
                    if (key.Time < 0 || key.Time > duration || time < left || time > right)
                    {
                        continue;
                    }
                    var y = row.Top + (key.IsVector ? 27 : 45 - 36 * (key.Value - min) / span);
                    if (y >= box.Top - 4 && y <= box.Bottom + 4)
                    {
                        yield return row.Selection with { KeyTime = key.Time };
                    }
                }
            }
            else if (!keys && row.IsTrack && box.Bottom >= row.Top + 3 && box.Top <= row.Top + row.Height - 4)
            {
                var clips = row.Track.Clips;
                for (var j = FirstEndingAtOrAfter(clips, start); j < clips.Length && clips[j].Start <= end; j++)
                {
                    yield return new(row.Track.Id, clips[j].Id);
                }
            }
        }
    }
}
