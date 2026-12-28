using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;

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
    private static readonly Pen wave = new(audio);
    private static readonly Pen line = new(notes, 1.4);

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

    public static (double Min, double Span) ValueRange(AnimationCurve curve)
    {
        var min = curve.Keys.Min(k => k.IsVector ? Math.Min(k.Vector.X, k.Vector.Y) : k.Value);
        var max = curve.Keys.Max(k => k.IsVector ? Math.Max(k.Vector.X, k.Vector.Y) : k.Value);
        return min == max ? (min - .5, 1) : (min, max - min);
    }

    public static void DrawMedia(DrawingContext context, TimelineEditorViewModel editor, Clip clip, double top,
        TimelineRange range, double width)
    {
        if (clip.AssetId is not { } id || !clip.HasSound && clip.Kind != ClipKind.Midi)
        {
            return;
        }
        using var transform = context.PushTransform(Matrix.CreateTranslation(TimelineBoard.HEADER, top + 20));
        if (clip.HasSound && editor.Pipeline is { } pipeline && pipeline.Peaks(id) is { Length: > 0 } peaks)
        {
            var offset = clip.Start + (pipeline.AudioOffset(id) - clip.SourceIn) / clip.Speed;
            AudioTimeline.DrawWaveform(context, range, new(width, 20), peaks, offset,
                pipeline.TrackLength(id) / clip.Speed, wave);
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
