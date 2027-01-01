using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal static class TimelineDrawing
{
    private static IBrush VisualBrush => WorkbenchTheme.Brush("WorkbenchPortLayer");
    private static IBrush NotesBrush => WorkbenchTheme.Brush("WorkbenchPortSeries");
    private static IBrush AudioBrush => WorkbenchTheme.Brush("WorkbenchEnvelope");
    private static IBrush GroupBrush => WorkbenchTheme.Brush("WorkbenchWarning");
    private static IBrush VideoFill => WorkbenchTheme.Brush("WorkbenchClipVideo");
    private static IBrush PictureFill => WorkbenchTheme.Brush("WorkbenchClipImage");
    private static IBrush AudioFill => WorkbenchTheme.Brush("WorkbenchClipAudio");
    private static IBrush EffectFill => WorkbenchTheme.Brush("WorkbenchClipEffect");
    private static IBrush MidiFill => WorkbenchTheme.Brush("WorkbenchClipMidi");
    private static Pen LinePen => WorkbenchTheme.Stroke("WorkbenchPortSeries", 1.4);
    // Edits replace the key array. A weak key lets undo revisions and temporary drag previews expire with their owner.
    private static readonly ConditionalWeakTable<Keyframe[], TimelineCurveMetrics> curves = new();

    public static IBrush Tint(TrackKind kind) => kind == TrackKind.Group ? GroupBrush : VisualBrush;

    public static IBrush Tint(ClipKind kind) => kind switch
    {
        ClipKind.Effect or ClipKind.Shape => TimelinePaint.Effect,
        ClipKind.Audio => AudioBrush,
        ClipKind.Midi => NotesBrush,
        ClipKind.Text or ClipKind.Composition => GroupBrush,
        _ => VisualBrush
    };

    public static IBrush Fill(ClipKind kind) => kind switch
    {
        ClipKind.Midi => MidiFill,
        ClipKind.Effect or ClipKind.Shape => EffectFill,
        ClipKind.Text or ClipKind.Composition => MidiFill,
        ClipKind.Audio => AudioFill,
        ClipKind.Video => VideoFill,
        _ => PictureFill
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
                context.DrawLine(LinePen, new(X(note.Start), y), new(Math.Max(X(note.Start) + 1, X(note.End)), y));
            }
        }
        else
        {
            context.DrawLine(TimelinePaint.Edge, new(0, 10), new(width, 10));
        }
    }
}
