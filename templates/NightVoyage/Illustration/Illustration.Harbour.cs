using SkiaSharp;

namespace NightVoyage;

internal sealed partial class Illustration
{
    private void Harbour(bool rain)
    {
        var horizon = portrait ? 1364 : 716;
        var x = portrait ? 628 : 1360;
        var y = portrait ? 909 : 372;
        var radius = portrait ? 210 : 167;
        if (rain)
        {
            Fade(new(0, 0, w, horizon), 0xFF171530, 0xFF3E355D, 0xFF815375, 0xFFF68F83, 0xFFFFD790);
            Aura(237, 477, 980, 780, 0xDB211E40);
            Aura(x, 540, 790, 492, 0x9DF7B47C);
        }
        else
        {
            Fade(new(0, 0, w, horizon), 0xFF08112D, 0xFF10234A, 0xFF16486F, 0xFF329598, 0xFFB9D6B8);
            Aura(230, horizon - 221, 1150, 790, 0xEB081D36);
            Aura(x, y, 880, 760, 0x8C31AAAA);
            Sky(x, y);
        }
        Moon(x, rain ? y + 105 : y, radius, rain);
        Mist(horizon, rain);
        for (var i = 0; i < 4; i++)
        {
            Ridge(horizon - 17 * (3 - i), i, rain);
        }
        if (rain)
        {
            City(horizon);
        }
        var glowX = portrait ? x - 10 : x - 85;
        Water(horizon, glowX, rain);
        if (!rain)
        {
            Island(portrait ? 839 : 1620, horizon + 17, portrait ? .93f : 1);
            Birds(x - 135, y + 50);
        }
        else
        {
            Rain(horizon);
        }
        for (var i = 0; i < 58000; i++)
        {
            Dot(R(0, w), R(0, h), R(.3f, .95f), i % 2 == 0 ? 0x0F0B152Bu : 0x0DD4EAD9u);
        }
    }

    private void Sky(float x, float y)
    {
        for (var i = 0; i < 1850; i++)
        {
            var px = R(0, w);
            var py = R(0, y + 139);
            var radius = .38f + MathF.Pow(random.NextSingle(), 9) * 1.1f;
            Dot(px, py, radius, i % 5 == 0 ? 0xADFFD8AE : 0x8DB9DAE5);
        }
        for (var i = 0; i < 370; i++)
        {
            var px = R(0, w + 240);
            var py = y - 560 + px * .29f + R(-110, 105);
            Aura(px, py, R(70, 245), R(20, 60), 0x073DA09A);
        }
        for (var i = 0; i < 3500; i++)
        {
            var px = R(0, w);
            var py = y - 560 + px * .29f + R(-102, 95) + R(-102, 95);
            Dot(px, py, R(.25f, .92f), 0x62A0DBCD);
        }
        canvas.Save();
        canvas.Translate(x, y);
        canvas.RotateDegrees(-29);
        canvas.DrawOval(0, 0, 438, 268, Paint(0x65FFDC95, .95f));
        canvas.DrawOval(0, 0, 562, 295, Paint(0x2EC6E8F1, .85f));
        Star(-438, 0, 10, 0xFFFFEDAD);
        Dot(176, -245, 4, 0xFFECD7A2);
        canvas.Restore();
        foreach (var (dx, dy) in new[] { (-476, -160), (324, -123), (-177, -288), (146, -345) })
        {
            for (var i = 0; i < 46; i++)
            {
                var alpha = (uint)(165 - 3.5 * i);
                Line(x + dx + i * 2, y + dy - i, x + dx + i * 2 + 2, y + dy - i - 1, 1.4f,
                    (alpha << 24) | 0xFFEBBD);
            }
            Dot(x + dx, y + dy, 1.5f, 0xFFFFECCB);
        }
    }

    private void Moon(float x, float y, float radius, bool rain)
    {
        Aura(x, y, 620, 590, rain ? 0x9EFFAA55 : 0x51CBFFFF);
        Aura(x, y, radius * 1.45f, radius * 1.45f, 0x98FFF3BD);
        canvas.DrawCircle(x, y, radius * 1.19f, Paint(0x74FFDEAD, .9f));
        canvas.DrawCircle(x, y, radius * 1.24f, Paint(0x48EFFFAA, .85f));
        canvas.Save();
        using var disk = new SKPath();
        disk.AddCircle(x, y, radius);
        canvas.ClipPath(disk, antialias: true);
        var rect = new SKRect(x - radius, y - radius, x + radius, y + radius);
        if (rain)
        {
            Fade(rect, 0xFFFFFFD4, 0xFFFFDF95, 0xFFFFA975);
        }
        else
        {
            Fade(rect, 0xFFFFFFE0, 0xFFFFE4AE, 0xFFFFBC89);
        }
        for (var i = 0; i < 260; i++)
        {
            var angle = R(0, 6.28f);
            var r = radius * R(.54f, 1.04f);
            Dot(x + MathF.Cos(angle) * r, y + MathF.Sin(angle) * r, R(1, 26), 0x0EEEA67D);
        }
        for (var i = 0; i < 11000; i++)
        {
            Dot(x + R(-radius, radius), y + R(-radius, radius), R(.35f, 1.7f), 0x25FFFEE0);
        }
        canvas.Restore();
    }

    private void Mist(float horizon, bool rain)
    {
        for (var i = 0; i < 45; i++)
        {
            var cx = R(-90, w + 90);
            var cy = horizon - R(108, 312);
            var span = R(96, 450);
            var size = R(3, 18);
            Fill(rain ? 0x42AF6386u : 0x305DBBBFu, new(cx - span, cy + 5), new(cx - span * .37f, cy - size * .42f),
                new(cx - span * .17f, cy - size), new(cx + span * .04f, cy - size * .72f),
                new(cx + span * .19f, cy - size * .4f), new(cx + span * .42f, cy - size * .49f),
                new(cx + span, cy - size * .1f));
            Line(cx - span * .48f, cy + 8, cx + span * .65f, cy + 5, R(.4f, 2), 0x46FFF0D4);
        }
    }

    private void Ridge(float horizon, int layer, bool rain)
    {
        uint[] colors = rain ? [0xFFBD6D7B, 0xFF975574, 0xFF6A4867, 0xFF473656] :
            [0xFF418F9E, 0xFF236480, 0xFF163F5E, 0xFF0C293E];
        var points = new List<SKPoint> { new(0, horizon + 100) };
        var last = 0f;
        var phase = R(1, 5);
        for (var px = 0f; px < w + 31; px += R(6, 21))
        {
            var edge = MathF.Pow(MathF.Abs(px / w - .65f) * 1.7f, 1.4f);
            var wave = MathF.Abs(MathF.Sin(px / (119 + layer * 15) + phase)) * 40;
            var noise = 7 * MathF.Sin(px / 13 + phase) + 17 * MathF.Sin(px / 61 + phase);
            last = last * .64f + R(-12, 12);
            var height = edge * (225 - layer * 38) + wave + noise + last + 14 * (3 - layer);
            points.Add(new(px, horizon - Math.Max(height * (rain ? .65f : 1f), 3)));
        }
        points.Add(new(w, horizon + 100));
        Fill(colors[layer], [.. points]);
        for (var i = 2; i < points.Count - 1; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if ((a.X < w * .65f) == (a.Y < b.Y))
            {
                Fill(0x119FDED9, a, b, new(a.X + (b.Y - a.Y) * 1.3f, horizon));
            }
            if (layer == 3 && !rain)
            {
                for (var j = 0; j < 4; j++)
                {
                    var cx = a.X + (b.X - a.X) * j / 4;
                    var cy = a.Y + (b.Y - a.Y) * j / 4;
                    Fill(colors[layer], new(cx - 3, cy + 2), new(cx, cy - R(1, 18)), new(cx + 3, cy + 3));
                }
            }
        }
    }
}
