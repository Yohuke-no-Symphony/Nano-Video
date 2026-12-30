using SkiaSharp;
using NanoVideo.Core.Frames;
using static NanoVideo.Rendering.Effects.EffectInk;

namespace NanoVideo.Rendering.Effects;

internal sealed class NoteRows
{
    private readonly NoteLayout layout;
    private readonly EffectFrame data;
    private readonly int[] first;
    private readonly int[] groups;
    private readonly float height;
    private readonly float liftProgress;
    private readonly List<(string Name, float Y, SKColor Color, float Level)> labels = [];

    internal NoteRows(EffectFrame data)
    {
        this.data = data;
        groups = data.TrackGroups();
        layout = data.Layout ?? NoteLayout.Create(data.Notes, groups, false, data.Definitions);
        first = new int[groups.Length];
        var style = data.Style;
        if (data.SwitchTime > 0 && style is not null && style.LiftEnd > style.LiftStart)
        {
            liftProgress = 1 - Ramp(style.LiftStart, style.LiftEnd, (float)data.Frame.TimeSeconds);
            Lift = style.Lift * liftProgress;
        }

        var levels = new float[NoteLayout.GroupCount(groups, data.Definitions)];
        var now = data.Frame.TimeSeconds;
        foreach (var note in data.Notes)
        {
            if (note.Track >= 0 && note.Track < groups.Length && note.Start <= now)
            {
                var group = groups[note.Track];
                var delta = Math.Max(0, now - note.End);
                levels[group] = Math.Max(levels[group], note.Velocity * (float)Math.Exp(-8 * delta));
            }
        }

        var count = 0;
        var tracks = Enumerable.Range(0, groups.Length).GroupBy(track => groups[track]).OrderBy(g => g.Key);
        var spans = new List<(int Id, int Start, int End, string Label)>();
        foreach (var group in tracks)
        {
            var start = count;
            foreach (var track in group.OrderBy(track => TrackStyle(track)?.Order ?? 0))
            {
                first[track] = count;
                count += layout.Voices(track);
            }
            if (GroupStyle(group.Key)?.HideFinished == true && data.SwitchTime > 0 &&
                layout.LastStart(group.Key) < data.SwitchTime)
            {
                count = start;
                continue;
            }
            spans.Add((group.Key, start, count, Name(group.Key, group.First())));
        }
        height = 168f / Math.Max(1, count);
        if (data.Frame.TimeSeconds < data.SwitchTime && style?.IntroLabels is { Length: > 0 } intro)
        {
            foreach (var label in intro)
            {
                var track = Array.IndexOf(groups, label.Group);
                if (track >= 0)
                {
                    labels.Add((label.Name ?? Name(label.Group, track), label.Y - Lift * label.Lift,
                        Tint(label.Group, label.ColorIndex), levels[label.Group]));
                }
            }
            return;
        }
        foreach (var span in spans)
        {
            var rows = GroupStyle(span.Id)?.LabelRows ?? 0;
            var center = rows > 0 && span.End - span.Start >= rows
                ? span.End - rows * .5f : (span.Start + span.End) * .5f;
            labels.Add((span.Label, 8 + center * height, Tint(span.Id, 0), levels[span.Id]));
        }
    }

    internal float Lift { get; }

    private NoteGroupStyle? GroupStyle(int id) => data.Style?.Groups.ElementAtOrDefault(id);

    private NoteTrackStyle? TrackStyle(int id) => data.Style?.Tracks.ElementAtOrDefault(id);

    private string Name(int id, int track) =>
        data.GroupNames?.ElementAtOrDefault(id) ?? data.Definitions?.ElementAtOrDefault(id)?.Name ??
        data.TrackNames.ElementAtOrDefault(track) ?? "";

    private SKColor Tint(int group, int index)
    {
        var extra = GroupStyle(group)?.AdditionalColors;
        if (extra is { Length: > 0 })
        {
            var slot = index % (extra.Length + 1);
            if (slot > 0)
            {
                return new SKColor(extra[slot - 1]);
            }
        }
        return new SKColor(data.GroupColor(group));
    }

    internal void DrawLabels(SKCanvas canvas)
    {
        using var paint = new SKPaint { IsAntialias = true };
        foreach (var (name, center, color, level) in labels)
        {
            using var font = Font(name, 17.5f);
            Glow(canvas, 24.5f, center, 34, 27, Opacity(color, 0.4f * level));
            paint.Color = color;
            canvas.DrawRect(23, center - 7.5f, 3, 15, paint);
            paint.Color = Ivory;
            var scale = Math.Min(1, 64 / Math.Max(1, font.MeasureText(name)));
            using var save = new SKAutoCanvasRestore(canvas);
            canvas.Translate(40, center);
            canvas.Scale(scale, scale);
            Label(canvas, name, 0, 0, font, paint, SKTextAlign.Left);
        }
    }

    internal void DrawNote(SKCanvas canvas, NoteEvent note, float speed)
    {
        var id = note.Track;
        if (id < 0 || id >= groups.Length)
        {
            return;
        }
        var group = groups[id];
        var row = first[id] + layout.Seat(note);
        var style = TrackStyle(id);
        var now = data.Frame.TimeSeconds;
        var end = note.End;
        if (style is { DurationScale: < 1 })
        {
            end = note.Start + (note.End - note.Start) * style.DurationScale;
        }
        else if (style is { DurationScale: > 1 })
        {
            end = Math.Max(end, Math.Min(note.Start + (note.End - note.Start) * style.DurationScale,
                layout.NextStart(note) - style.Gap / speed));
        }
        var x = 960 + (float)((note.Start - now) * speed);
        var right = 960 + (float)((end - now) * speed);
        if (right <= 109 || x >= 1920)
        {
            return;
        }
        var center = 8 + (row + .5f) * height;
        var pitchHeight = height * (style?.PitchScale ?? .155f);
        var half = height * (style?.HalfHeight ?? .262f);
        // Switch positions at note onset so transitions at the playhead preserve sustained notes.
        if (note.Start < data.SwitchTime && style?.IntroY is { } y)
        {
            center = y - Lift * style.IntroLift;
            pitchHeight = style.IntroPitchHeight;
            half = (style.IntroHalfHeight ?? half) + liftProgress * style.IntroHalfHeightDelta;
        }
        center -= layout.PitchPosition(note, data.LowPitches, data.HighPitches) * pitchHeight;
        var radius = Math.Min(half * .65f, (right - x) / 2);
        var tint = Tint(group, style?.ColorIndex ?? row);
        var on = note.Start > now ? 0 : Math.Clamp(data.Gain * (float)Math.Exp(-Math.Max(0, now - note.End) * 9.56), 0, 1);
        var value = (0.64f + 0.34f * note.Velocity) * (right < 960 ? 0.49f : 1);
        var light = Mix(Mix(SKColors.Black, tint, value), Mix(tint, Ivory, 0.78f), on);
        using var paint = new SKPaint { Color = Opacity(tint, 0.075f + 0.19f * on), IsAntialias = true };
        canvas.DrawRoundRect(x - 1, center - half - 1, right - x + 2, 2 * half + 2, radius + 1, radius + 1, paint);
        using var gradient = SKShader.CreateLinearGradient(new(x, center - half), new(x, center + half),
            [Mix(light, Ivory, 0.18f), Mix(light, SKColors.Black, 0.19f * (1 - on))], SKShaderTileMode.Clamp);
        paint.Color = SKColors.White;
        paint.Shader = gradient;
        canvas.DrawRoundRect(x, center - half, right - x, 2 * half, radius, radius, paint);
        if (note.IsActive(now))
        {
            Glow(canvas, 960, center, 58, 24, Opacity(Ivory, 0.39f));
        }
    }
}
