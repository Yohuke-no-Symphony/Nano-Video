using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal static class TimelineDrawing
{
    private static readonly IBrush visual = Brush.Parse("#85B9DD");
    private static readonly IBrush notes = Brush.Parse("#CDB0F5");
    private static readonly IBrush audio = Brush.Parse("#77D9BE");
    private static readonly IBrush group = Brush.Parse("#DDC399");
    private static readonly IBrush videoFill = Brush.Parse("#354E63");
    private static readonly IBrush pictureFill = Brush.Parse("#3C536D");
    private static readonly IBrush audioFill = Brush.Parse("#20413C");
    private static readonly IBrush effectFill = Brush.Parse("#57496F");
    private static readonly IBrush midiFill = Brush.Parse("#3C344F");
    private static readonly Pen line = new(notes, 1.4);
    // Edits replace the key array. A weak key lets undo revisions and temporary drag previews expire with their owner.
    private static readonly ConditionalWeakTable<Keyframe[], TimelineCurveMetrics> curves = new();

    public static IBrush Tint(TrackKind kind) => kind == TrackKind.Group ? group : visual;

    public static IBrush Tint(ClipKind kind) => kind switch
    {
        ClipKind.Effect or ClipKind.Shape => TimelinePaint.Effect,
        ClipKind.Audio => audio,
        ClipKind.Midi => notes,
        ClipKind.Text or ClipKind.Composition => group,
        _ => visual
    };

    public static IBrush Fill(ClipKind kind) => kind switch
    {
        ClipKind.Midi => midiFill,
        ClipKind.Effect or ClipKind.Shape => effectFill,
        ClipKind.Text or ClipKind.Composition => midiFill,
        ClipKind.Audio => audioFill,
        ClipKind.Video => videoFill,
        _ => pictureFill
    };

    internal static TimelineCurveMetrics Metrics(AnimationCurve curve) =>
        curves.GetValue(curve.Keys, static keys => new TimelineCurveMetrics(keys));

    public static (double Min, double Span) ValueRange(AnimationCurve curve) => Metrics(curve).Values;

    // Search in the caller's coordinates so zooming and floating-point rounding cannot move edge keys.
    internal static (int First, int End) KeyWindow<T>(T[] keys, double left, double right, Func<T, double> position,
        bool ordered = true)
    {
        if (!ordered || keys.Length == 0)
        {
            return (0, keys.Length);
        }
        var first = position(keys[0]) < left ? Bound(1, left, false) : 0;
        var end = position(keys[^1]) > right ? Bound(first, right, true) : keys.Length;
        return (first, end);

        int Bound(int low, double edge, bool upper)
        {
            var high = keys.Length;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                var x = position(keys[middle]);
                if (upper ? x <= edge : x < edge)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            return low;
        }
    }

    public static void DrawMedia(DrawingContext context, TimelineEditorViewModel editor, Clip clip, double top,
        TimelineRange range, double headerWidth, double width, TimelineRow row)
    {
        if (clip.AssetId is not { } id || !clip.HasSound && clip.Kind != ClipKind.Midi)
        {
            return;
        }
        using var transform = context.PushTransform(Matrix.CreateTranslation(headerWidth, top + 20));
        if (clip.HasSound)
        {
            editor.AudioView?.Draw(context, clip, id, row, range, width);
        }
        else if (clip.Kind == ClipKind.Midi && editor.Pipeline?.Performance(id) is { } score)
        {
            var start = clip.SourceTime(Math.Max(range.Start, clip.Start));
            var end = clip.SourceTime(Math.Min(clip.End, range.Start + range.Span));
            double X(double t) => range.Pixel(clip.Start + (t - clip.SourceIn) / clip.Speed, width);
            foreach (var note in score.Query(start, end))
            {
                var y = 20 * (1 - note.Pitch / 127d);
                context.DrawLine(line, new(X(note.Start), y), new(Math.Max(X(note.Start) + 1, X(note.End)), y));
            }
        }
        else
        {
            context.DrawLine(TimelinePaint.Edge, new(0, 10), new(width, 10));
        }
    }
}
