using Avalonia;
using Avalonia.Media;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;

namespace VisualMusic.Desktop.Timeline;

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

    public static IBrush Tint(TrackKind kind) => kind switch
    {
        TrackKind.Visual => visual,
        TrackKind.Midi => notes,
        TrackKind.Audio => audio,
        _ => group
    };

    public static IBrush Fill(ClipKind kind) => kind switch
    {
        ClipKind.Midi => midiFill,
        ClipKind.Effect => effectFill,
        ClipKind.Audio => audioFill,
        ClipKind.Video => videoFill,
        _ => pictureFill
    };

    public static (double Min, double Span) ValueRange(AnimationCurve curve)
    {
        var min = curve.Keys.Min(k => k.Value);
        var max = curve.Keys.Max(k => k.Value);
        return min == max ? (min - .5, 1) : (min, max - min);
    }

    public static void DrawMedia(DrawingContext context, TimelineEditorViewModel editor, Clip clip, double top,
        TimelineRange range, double width)
    {
        if (clip.AssetId is not { } id || clip.Kind is not (ClipKind.Audio or ClipKind.Midi))
        {
            return;
        }
        using var transform = context.PushTransform(Matrix.CreateTranslation(TimelineBoard.HEADER, top + 20));
        if (clip.Kind == ClipKind.Audio && editor.Pipeline?.Peaks(id) is { Length: > 0 } peaks)
        {
            AudioTimeline.DrawWaveform(context, range, new(width, 20), peaks, clip.Start - clip.SourceIn / clip.Speed,
                (clip.SourceDuration ?? clip.Duration * clip.Speed) / clip.Speed, wave);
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
