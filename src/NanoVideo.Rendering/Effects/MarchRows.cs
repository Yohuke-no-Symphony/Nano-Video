using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;
using static NanoVideo.Rendering.Effects.EffectInk;

namespace NanoVideo.Rendering.Effects;

internal sealed class MarchRows
{
    private readonly NoteLayout layout;
    private readonly EffectFrame data;
    private readonly int[] first;
    private readonly int[] groups;
    private readonly int count;
    private readonly float height;
    private readonly float lift;
    private readonly float drumOnly;
    private readonly List<(string Name, float Y, SKColor Color, float Level)> labels = [];

    internal MarchRows(EffectFrame data)
    {
        this.data = data;
        groups = InstrumentGroups.March(data.TrackNames, data.Groups);
        layout = data.Layout ?? NoteLayout.Create(data.Notes, groups, false);
        first = new int[groups.Length];
        drumOnly = data.SwitchTime > 0 ? 1 - Ramp(3.55f, 4.85f, (float)data.Frame.TimeSeconds) : 0;
        lift = 47 * drumOnly;
        var tracks = Enumerable.Range(0, groups.Length).GroupBy(track => groups[track]).OrderBy(g => g.Key);
        var spans = new List<(int Id, int Start, int End)>();
        foreach (var group in tracks)
        {
            var start = count;
            foreach (var track in group.OrderBy(track => DrumOrder(data.TrackNames[track])))
            {
                first[track] = count;
                count += layout.Voices(track);
            }
            if (group.Key == 5 && data.SwitchTime > 0 &&
                layout.LastStart(5) < data.SwitchTime)
            {
                count = start;
                continue;
            }
            spans.Add((group.Key, start, count));
        }
        height = 168f / Math.Max(1, count);
        if (data.Frame.TimeSeconds < data.SwitchTime)
        {
            AddIntro(5, 51.5f - lift * 0.38f, Name(5));
            if (data.TrackNames.Any(InstrumentGroups.IsSnare))
            {
                AddIntro(4, 113 - lift * 0.8f, LanguageCatalog.DefaultText("InstrumentSnare"));
            }
            if (data.TrackNames.Any(InstrumentGroups.IsBassDrum))
            {
                AddIntro(4, 155 - lift * 0.6f, LanguageCatalog.DefaultText("InstrumentBassDrum"));
            }
        }
        else
        {
            foreach (var span in spans)
            {
                var level = Activity(span.Id);
                var center = span.Id == 4 && span.End - span.Start >= 3
                    ? span.End - 1.5f : (span.Start + span.End) * 0.5f;
                labels.Add((Name(span.Id), 8 + center * height, Tint(span.Id, 0), level));
            }
        }
    }

    private void AddIntro(int id, float y, string name)
    {
        if (groups.Contains(id))
        {
            labels.Add((name, y, id == 5 ? Tint(5, 0) : InstrumentGroups.IsSnare(name) ? Tint(4, 1) : Tint(4, 2), Activity(id)));
        }
    }

    private string Name(int id) => data.GroupNames is { } names && names.Length > id && !string.IsNullOrWhiteSpace(names[id])
        ? names[id] : InstrumentGroups.MarchCaption(id);

    private float Activity(int group)
    {
        var now = data.Frame.TimeSeconds;
        var level = 0f;
        foreach (var note in data.Notes)
        {
            if (note.Track < 0 || note.Track >= groups.Length || groups[note.Track] != group || note.Start > now)
            {
                continue;
            }
            var delta = Math.Max(0, now - note.End);
            level = Math.Max(level, note.Velocity * (float)Math.Exp(-8 * delta));
        }
        return level;
    }

    private static int DrumOrder(string name) =>
        InstrumentGroups.IsBassDrum(name) ? 2 : InstrumentGroups.IsSnare(name) ? 1 : 0;

    private static SKColor Tint(int group, int index)
    {
        ReadOnlySpan<uint> colors =
        [
            0xffffd670, 0xffffb84d, 0xffffc26b, 0xffffa84d,
            0xffff8c59, 0xffff9c6b, 0xffff8052, 0xffff7357,
            0xffff80a1, 0xffff739c, 0xfff787bd, 0xffe37dc9,
            0xffb5a6ff, 0xffc2deff, 0xff75d9ff, 0xff6ee8d1, 0xff82f5d9
        ];
        var slot = group switch
        {
            0 => index % 4,
            1 => 4 + index % 4,
            2 => 8 + index % 4,
            3 => 12,
            4 => 13 + index % 3,
            _ => 16
        };
        return new SKColor(colors[slot]);
    }

    internal void DrawLabels(SKCanvas canvas)
    {
        using var paint = new SKPaint { IsAntialias = true };
        using var font = Font(LanguageCatalog.DefaultText("InstrumentLabel"), 17.5f);
        foreach (var (name, center, color, level) in labels)
        {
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
        var lead = note.Start < data.SwitchTime;
        var snare = InstrumentGroups.IsSnare(data.TrackNames[id]);
        var now = data.Frame.TimeSeconds;
        var end = snare ? Math.Max(note.End, Math.Min(note.Start + (note.End - note.Start) * 2.25,
            layout.NextStart(note) - 3 / speed)) : note.End;
        var x = 960 + (float)((note.Start - now) * speed);
        var right = 960 + (float)((end - now) * speed);
        if (right <= 109 || x >= 1920)
        {
            return;
        }
        var center = lead
            ? group != 4 ? 51.5f : snare ? 113 - lift * 0.8f : 155 - lift * 0.6f
            : 8 + (row + 0.5f) * height;
        if (!snare)
        {
            center -= layout.PitchPosition(note, data.LowPitches, data.HighPitches) * (lead ? 32 : height * 0.155f);
        }
        var half = lead ? snare ? 3.15f + drumOnly * 0.85f : 4.2f : height * (snare ? 0.224f : 0.262f);
        var radius = Math.Min(half * 0.65f, (right - x) / 2);
        var tint = Tint(group, group == 4 ? DrumOrder(data.TrackNames[id]) : row);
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
