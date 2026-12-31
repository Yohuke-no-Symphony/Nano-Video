using SkiaSharp;
using NanoVideo.Core.Frames;
using static NanoVideo.Rendering.Effects.ArcRail;
using static NanoVideo.Rendering.Effects.EffectInk;

namespace NanoVideo.Rendering.Effects;

public static class ArcEffects
{
    public static void DrawLanes(SKCanvas canvas, EffectFrame data)
    {
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate((data.AnchorX - 0.5f) * 1920, (data.AnchorY - 0.5f) * 1080);
        var rail = new ArcRail(data.ArcHeight);
        var groups = data.TrackGroups();
        var layout = data.Layout ?? NoteLayout.Create(data.Notes, groups, true, data.Definitions);
        var active = Levels(data, groups);
        var now = data.Frame.TimeSeconds;
        var lead = data.Speed > 0 ? 474d / data.Speed : 1.58;
        var laneWidth = RADIUS * 2 / active.Length;
        var holdSeconds = data.Style?.HoldSeconds ?? 0;
        DrawRoads(canvas, rail, data, active, lead, laneWidth);
        var visible = data.Notes.Where(n => n.Track >= 0 && n.Track < groups.Length &&
            n.Start <= now + lead && n.End >= now - 0.34).OrderByDescending(n => n.Start).ToArray();
        foreach (var note in visible)
        {
            if (note.End > now && note.End - note.Start >= holdSeconds)
            {
                var (x, width, tint) = Placement(note, layout, groups, data, laneWidth);
                DrawHold(canvas, rail, x, width, Scale(note.End - now, lead), Scale(note.Start - now, lead), tint, note.Start <= now);
            }
        }
        foreach (var note in visible)
        {
            var (x, width, tint) = Placement(note, layout, groups, data, laneWidth);
            var scale = Scale(note.Start - now, lead);
            DrawHead(canvas, rail, rail.Point(x, scale), width * scale, scale, tint, note, now, holdSeconds);
        }
    }

    public static void DrawSpectrum(SKCanvas canvas, EffectFrame data)
    {
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate((data.AnchorX - 0.5f) * 1920, (data.AnchorY - 0.5f) * 1080);
        var rail = new ArcRail(data.ArcHeight);
        var groups = data.TrackGroups();
        var active = Levels(data, groups);
        var accent = data.Color == 0 ? Gold : new SKColor(data.Color);
        using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        var bands = data.Style?.Bands ?? Math.Max(1, data.Spectrum.Length);
        var count = checked(bands * 2);
        for (var i = 0; i < count; i++)
        {
            var x = CENTER - RADIUS + (i + 0.5f) * RADIUS / bands;
            var y = rail.Y(x) + 17;
            var band = i < bands ? bands - 1 - i : i - bands;
            var energy = data.Band(band, bands);
            var length = 3 + 62 * energy;
            var group = (int)((long)i * active.Length / count);
            var power = active[group];
            var hue = Mix(accent, new SKColor(data.GroupColor(group)), 0.63f + 0.35f * power);
            paint.Color = Opacity(Mix(hue, Ivory, 0.075f + 0.29f * energy), 0.75f + 0.22f * energy);
            paint.StrokeWidth = 4.1f;
            canvas.DrawLine(x, y, x, y + length, paint);
            paint.Color = Opacity(Ivory, 0.27f + 0.48f * power);
            paint.StrokeWidth = 2.1f;
            canvas.DrawLine(x, y, x, y + length * 0.27f, paint);
            Glow(canvas, x, y + length * 0.4f, 18, 35 + length * 1.63f, Opacity(hue, energy * (0.12f + 0.20f * power)));
            paint.Color = Opacity(Mix(hue, Ivory, 0.38f), 0.21f + energy * 0.78f);
            canvas.DrawCircle(x, y + length + 4.8f, 1.32f, paint);
        }
    }

    public static void DrawStage(SKCanvas canvas, EffectFrame data) => ChapterStage.Draw(canvas, data);

    private static float[] Levels(EffectFrame data, int[] groups)
    {
        var levels = new float[Math.Max(1, NoteLayout.GroupCount(groups, data.Definitions))];
        var now = data.Frame.TimeSeconds;
        foreach (var note in data.Notes)
        {
            if (note.Track < 0 || note.Track >= groups.Length || note.Start > now || note.End < now - 0.34)
            {
                continue;
            }
            var attack = (float)Math.Exp(-10 * (now - note.Start));
            var sustain = Ramp(-0.16f, 0, (float)(note.End - now));
            var power = (0.46f + 0.54f * note.Velocity) * (0.51f * sustain + 0.49f * attack);
            var group = groups[note.Track];
            levels[group] = Math.Max(levels[group], Math.Clamp(power * data.Gain, 0, 1));
        }
        return levels;
    }

    private static (float X, float Width, SKColor Tint) Placement(NoteEvent note, NoteLayout layout,
        int[] groups, EffectFrame data, float laneWidth)
    {
        var group = groups[note.Track];
        var columnWidth = laneWidth / layout.Columns(group);
        var x = group * laneWidth - RADIUS + (layout.Seat(note) + 0.5f) * columnWidth;
        return (x, 0.85f * columnWidth, Hue(group, data));
    }

    private static SKColor Hue(int group, EffectFrame data)
    {
        var color = new SKColor(data.GroupColor(group));
        return data.Color == 0 ? color : Mix(color, new SKColor(data.Color), .65f);
    }

    private static void DrawRoads(SKCanvas canvas, ArcRail rail, EffectFrame data, float[] active, double lead, float laneWidth)
    {
        using var paint = new SKPaint { IsAntialias = true };
        var beat = data.Pulse;
        for (var group = 0; group < active.Length; group++)
        {
            var x = (group + .5f) * laneWidth - RADIUS;
            var hue = Hue(group, data);
            var power = active[group];
            using var strip = rail.Strip(x, laneWidth - Math.Min(2, laneWidth * .25f), HORIZON, 1);
            using var gradient = SKShader.CreateLinearGradient(rail.Point(x, HORIZON), rail.Point(x, 1),
                [new SKColor(6, 10, 23, 0), new SKColor(6, 10, 23, 165),
                    Opacity(Mix(new(6, 10, 23), hue, 0.15f + power * 0.19f), 0.85f)],
                [0, 0.35f, 1], SKShaderTileMode.Clamp);
            paint.Shader = gradient;
            paint.Style = SKPaintStyle.Fill;
            paint.Color = SKColors.White;
            canvas.DrawPath(strip, paint);
            paint.Shader = null;
            var center = rail.Point(x, 1);
            Glow(canvas, center.X, center.Y, laneWidth * 1.8f, 106, Opacity(hue, 0.11f + power * 0.28f));
            paint.Style = SKPaintStyle.Stroke;
            paint.Color = Opacity(hue, 0.64f + 0.33f * power);
            paint.StrokeWidth = 3.8f;
            var margin = Math.Min(4, laneWidth * .25f);
            rail.Across(canvas, x - laneWidth / 2 + margin, x + laneWidth / 2 - margin, 1, 6, paint);
        }
        for (var i = 0; i <= active.Length; i++)
        {
            var x = i * laneWidth - RADIUS;
            var edge = i == 0 || i == active.Length;
            var top = rail.Point(x, HORIZON);
            var bottom = rail.Point(x, 1);
            var color = edge ? Gold : new SKColor(166, 189, 235);
            using var path = new SKPath();
            path.MoveTo(top);
            rail.Bend(path, top, bottom);
            using var gradient = SKShader.CreateLinearGradient(top, bottom,
                [color.WithAlpha(0), Opacity(color, edge ? 0.72f : 0.41f)], [0, 0.5f], SKShaderTileMode.Clamp);
            paint.Color = SKColors.White;
            paint.Shader = gradient;
            paint.StrokeWidth = edge ? 1.9f : 1.3f;
            canvas.DrawPath(path, paint);
            paint.Shader = null;
            Star(canvas, bottom.X, bottom.Y, edge ? 12 + beat * 5 : 5, edge ? Ivory : Gold);
        }
        var now = data.Frame.TimeSeconds;
        foreach (var bar in data.Bars)
        {
            if (bar > now + lead)
            {
                break;
            }
            if (bar >= now)
            {
                var scale = Scale(bar - now, lead);
                paint.Color = Opacity(Gold, 0.22f * Ramp(0.41f, 0.63f, scale));
                paint.StrokeWidth = 1.4f;
                rail.Across(canvas, -RADIUS, RADIUS, scale, 0, paint);
            }
        }
        paint.Color = Opacity(Gold, 0.31f + 0.2f * beat);
        paint.StrokeWidth = 5.5f;
        rail.Across(canvas, -RADIUS, RADIUS, 1, 0, paint);
        paint.Color = Opacity(Ivory, 0.91f);
        paint.StrokeWidth = 1.8f;
        rail.Across(canvas, -RADIUS, RADIUS, 1, 0, paint);
        var progress = data.ChapterDuration > 0 ? (float)Math.Clamp(data.ChapterTime / data.ChapterDuration, 0, 1) : 0;
        var cursor = -RADIUS + 2 * RADIUS * progress;
        paint.StrokeWidth = 1.6f;
        rail.Across(canvas, -RADIUS, cursor, 1, 10.5f, paint);
        var point = rail.Point(cursor, 1, 10.5f);
        Star(canvas, point.X, point.Y, 13 + beat * 3, Gold);
        Star(canvas, point.X, point.Y, 7, Ivory);
    }

    private static void DrawHold(SKCanvas canvas, ArcRail rail, float x, float width, float far, float near, SKColor hue, bool pressed)
    {
        using var strip = rail.Strip(x, width * 0.72f, far, near);
        var top = rail.Point(x, far);
        var bottom = rail.Point(x, near);
        var opacity = pressed ? 1 : 0.77f;
        using var gradient = SKShader.CreateLinearGradient(top, bottom,
            [Opacity(hue, opacity * Ramp(677, 730, top.Y) * 0.45f), Opacity(Mix(hue, Ivory, 0.28f), opacity * 0.83f)],
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = gradient };
        canvas.DrawPath(strip, paint);
        paint.Shader = null;
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = Opacity(Mix(hue, Ivory, 0.52f), 0.69f * opacity);
        paint.StrokeWidth = 1.3f;
        canvas.DrawPath(strip, paint);
        paint.StrokeWidth = 3.4f * far;
        rail.Across(canvas, x - width * 0.35f, x + width * 0.35f, far, 0, paint);
    }

    private static void DrawHead(SKCanvas canvas, ArcRail rail, SKPoint p, float width, float scale, SKColor hue, NoteEvent note, double now, double holdSeconds)
    {
        var age = now - note.Start;
        var end = note.End - note.Start >= holdSeconds ? note.End : note.Start + 0.028;
        var opacity = Ramp(679, 727, p.Y) * Ramp(0.094f, 0, (float)(now - end));
        var velocity = 0.42f + note.Velocity * 0.58f;
        var height = (11.2f + note.Velocity * 3.4f) * scale;
        var hit = age < 0 ? 0 : (float)Math.Exp(-age * 14);
        Glow(canvas, p.X, p.Y, width * 2, height * 4, Opacity(hue, opacity * velocity * (0.38f + hit * 0.35f)));
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate(p.X, p.Y);
        canvas.RotateRadians(MathF.Atan(-2 * rail.Height * (p.X - CENTER) / (RADIUS * RADIUS)));
        using var paint = new SKPaint { IsAntialias = true, Color = Opacity(new(5, 7, 18), 0.94f * opacity) };
        var rect = SKRect.Create(-width / 2, -height / 2, width, height);
        canvas.DrawRoundRect(rect.Left, rect.Top + 2, width, height, height / 2, height / 2, paint);
        using var gradient = SKShader.CreateLinearGradient(new(0, rect.Top), new(0, rect.Bottom),
            [Ivory, Mix(hue, Ivory, 0.45f + hit * 0.55f), Mix(hue, Ivory, hit * 0.67f), SKColors.Black],
            [0, 0.29f, 0.74f, 1], SKShaderTileMode.Clamp);
        paint.Color = Opacity(SKColors.White, opacity);
        paint.Shader = gradient;
        canvas.DrawRoundRect(rect, height / 2, height / 2, paint);
        paint.Shader = null;
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = Opacity(Ivory, opacity * 0.83f);
        paint.StrokeWidth = 1;
        canvas.DrawRoundRect(rect, height / 2, height / 2, paint);
        if (age.TotalSeconds is < 0 or >= 0.32)
        {
            return;
        }
        var f = (float)(age / 0.32);
        var decay = (1 - f) * (1 - f) * velocity;
        paint.Color = Opacity(hue, decay);
        paint.StrokeWidth = 1.5f;
        canvas.DrawOval(0, 0, width * (0.42f + f * 0.92f), 7.5f + 21 * f, paint);
        Glow(canvas, 0, 0, width * 2.7f, 38, Opacity(Ivory, 0.74f * decay));
        Star(canvas, 0, 0, 9 + 11 * velocity, Opacity(Ivory, decay));
        for (var k = 0; k < 4; k++)
        {
            var seed = 17 * note.Pitch + 31 * note.Track + 137 * k;
            var x = MathF.Sin(seed) * width * (0.35f + 0.72f * f);
            var y = -f * (83 + 35 * MathF.Sin(seed * 5)) + 32 * f * f;
            Star(canvas, x, y, 4, Opacity(Ivory, decay), seed);
        }
    }
}
