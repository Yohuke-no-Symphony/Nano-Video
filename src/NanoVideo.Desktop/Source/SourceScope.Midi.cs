using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourceScope
{
    private static IBrush BlackKeyBrush => WorkbenchTheme.Brush("WorkbenchField");
    private static IBrush NoteTextBrush => WorkbenchTheme.Brush("WorkbenchOnAccent");
    private static readonly string[] pitches = ["C", "C♯", "D", "D♯", "E", "F", "F♯", "G", "G♯", "A", "A♯", "B"];

    private void DrawMidi(DrawingContext context, Rect content, ScorePerformance performance)
    {
        var score = performance.Score;
        var min = score.Notes.Length == 0 ? 48 : score.LowPitches.Min();
        var max = score.Notes.Length == 0 ? 72 : score.HighPitches.Max();
        var count = Math.Clamp(max - min + 5, 13, 128);
        var bottom = Math.Clamp((min + max + 1 - count) / 2, 0, 128 - count);
        var velocityHeight = content.Height >= 86 ? Math.Clamp(content.Height * .19, 18, 50) : 0;
        var grid = new Rect(content.X, content.Y, content.Width, content.Height - velocityHeight);
        var row = grid.Height / count;
        double Y(int pitch) => grid.Bottom - (pitch - bottom + 1) * row;
        for (var pitch = bottom; pitch < bottom + count; pitch++)
        {
            var y = Y(pitch);
            if (pitch % 12 is 1 or 3 or 6 or 8 or 10)
            {
                context.FillRectangle(BlackKeyBrush, new(0, y, grid.Width, row));
            }
            if (pitch % 12 == 0)
            {
                context.DrawLine(TimelinePaint.Edge, new(0, y + row), new(grid.Width, y + row));
            }
        }
        DrawBeats(context, content, score);
        if (velocityHeight > 0)
        {
            context.DrawLine(TimelinePaint.Edge, grid.BottomLeft, grid.BottomRight);
        }
        var tint = TimelineDrawing.Tint(ClipKind.Midi);
        foreach (var note in performance.Query(range.Start, range.Start + range.Span))
        {
            var x = Math.Max(0, range.Pixel(note.Start, grid.Width));
            var width = Math.Max(1, Math.Min(grid.Width, range.Pixel(note.End, grid.Width)) - x - 1);
            var y = Y(note.Pitch);
            var height = Math.Max(1.4, row - 1);
            using (context.PushOpacity(.42 + .58 * note.Velocity))
            {
                context.FillRectangle(tint, new(x, y, width, height), (float)Math.Min(2, width * .5));
                if (velocityHeight > 0 && note.Start >= range.Start)
                {
                    var level = Math.Max(1, note.Velocity * (velocityHeight - 4));
                    context.FillRectangle(tint, new(x, content.Bottom - level, 2, level));
                    context.DrawEllipse(tint, null, new(x + 1, content.Bottom - level), 2.4, 2.4);
                }
            }
            var titleX = note.Pitch % 12 == 0 ? Math.Max(x + 4, 26) : x + 4;
            var titleWidth = x + width - titleX - 4;
            if (row >= 13 && titleWidth > 26)
            {
                var label = $"{pitches[note.Pitch % 12]}{note.Pitch / 12 - 1}";
                if (titleWidth > 57)
                {
                    label += $"  ·  {Math.Round(note.Velocity * 127)}";
                }
                TimelinePaint.Label(context, label, titleX, y + height / 2, titleWidth, NoteTextBrush, 10);
            }
        }
        if (row * 12 >= 17)
        {
            for (var pitch = bottom; pitch < bottom + count; pitch++)
            {
                if (pitch % 12 == 0)
                {
                    var y = Math.Clamp(Y(pitch) + row / 2, grid.Y + 7, grid.Bottom - 7);
                    context.FillRectangle(AxisBadgeBrush, new(0, y - 7, 23, 14), 2);
                    TimelinePaint.Label(context, $"C{pitch / 12 - 1}", 3, y, 20, TimelinePaint.Muted, 9);
                }
            }
        }
    }

    private void DrawBeats(DrawingContext context, Rect content, EventScore score)
    {
        var index = Array.BinarySearch(score.Bars, range.Start);
        var begin = index < 0 ? Math.Max(0, ~index - 1) : index;
        var last = -5d;
        for (var i = begin; i < score.Bars.Length && score.Bars[i] < range.Start + range.Span; i++)
        {
            var start = score.Bars[i];
            var end = i + 1 < score.Bars.Length ? score.Bars[i + 1] : score.DurationSeconds;
            var x = range.Pixel(start, content.Width);
            if (x >= last + 4)
            {
                context.DrawLine(TimelinePaint.Connector, new(x, content.Y), new(x, content.Bottom));
                last = x;
            }
            if (score.PositionAt(start) is not { } bar || (end - start) / range.Span * content.Width < 12d * bar.Numerator)
            {
                continue;
            }
            // Tempo can change within a bar. Look up beat positions in the tempo map to within one display pixel.
            for (var beat = 2; beat <= bar.Numerator; beat++)
            {
                var lo = Math.Max(start, range.Start);
                var hi = Math.Min(end, range.Start + range.Span);
                bool Before(double time) => score.PositionAt(time) is { } position &&
                    position.Bar == bar.Bar && position.Beat < beat;
                if (!Before(lo) || Before(hi))
                {
                    continue;
                }
                while ((hi - lo) / range.Span * content.Width > 1)
                {
                    var mid = (lo + hi) / 2;
                    if (mid == lo || mid == hi)
                    {
                        break;
                    }
                    if (Before(mid))
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid;
                    }
                }
                var tick = range.Pixel(hi, content.Width);
                context.DrawLine(TimelinePaint.Grid, new(tick, content.Y), new(tick, content.Bottom));
            }
        }
    }
}
