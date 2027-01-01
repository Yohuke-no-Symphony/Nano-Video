using SkiaSharp;

namespace NightVoyage;

internal sealed partial class Illustration
{
    private void Water(float horizon, float x, bool rain)
    {
        if (rain)
        {
            Fade(new(0, horizon, w, h), 0xFFBD6180, 0xFF5B3860, 0xFF241F42, 0xFF15152F);
        }
        else
        {
            Fade(new(0, horizon, w, h), 0xFF207884, 0xFF0F5067, 0xFF0B354F, 0xFF06172D);
        }
        Aura(x, horizon, 570, h - horizon, rain ? 0xD8FFA062 : 0x9489DABE);
        Aura(x, horizon, 188, (h - horizon) * .75f, 0xC9FFE6A0);
        for (var i = 0; i < 6400; i++)
        {
            var depth = random.NextSingle();
            var px = R(0, w);
            var py = horizon + depth * (h - horizon);
            var length = R(1, 12 + 90 * depth);
            var light = rain ? 0x3BFFBFAF : 0x2C88D5DEu;
            var shade = rain ? 0x39191D40 : 0x350B2037u;
            Fill(i % 4 == 0 ? light : shade, new(px, py), new(px + length * .6f, py - R(.2f, 3f) * depth),
                new(px + length, py), new(px + length * .46f, py + R(.8f, 3.4f) * depth));
        }
        for (var i = 0; i < 1300; i++)
        {
            var depth = MathF.Pow(random.NextSingle(), 1.6f);
            var px = x + (R(-1, 1) + R(-1, 1)) * (88 + 112 * depth);
            var py = horizon + depth * (h - horizon);
            var length = R(1, 27 + 50 * depth);
            var alpha = (uint)(R(69, 219) * (1 - .91f * depth));
            var glow = (alpha << 24) | (i % 3 == 0 ? 0xFFFFF0u : 0xFFD595u);
            Line(px, py, px + length, py - R(-1, 1), R(.5f, 2.9f), glow);
        }
        for (var i = 0; i < 40; i++)
        {
            Star(x + R(-195, 206), horizon + R(4, h - horizon - 60), R(2, 9), 0xDEFFEDAB);
        }
        for (var i = 0; i < 97; i++)
        {
            var px = R(1, w);
            if (MathF.Abs(px - x) < 207)
            {
                continue;
            }
            var py = horizon - R(4, 8);
            Aura(px, py, 12, 9, 0x62FFB561);
            Dot(px, py, R(.6f, 2.1f), 0xFFFFE896);
            for (var j = 0; j < 10; j++)
            {
                var y = horizon + R(0, 77);
                Line(px - R(0, 4), y, px + R(0, 7), y, .8f, 0x70FFBE84);
            }
        }
    }

    private void Island(float x, float y, float scale)
    {
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(scale);
        Fill(0xFF071C31, new(-234, 18), new(-211, 4), new(-184, 3), new(-175, -12),
            new(-124, -18), new(-107, -47), new(-31, -75), new(4, -84), new(129, -60), new(189, -33),
            new(210, -40), new(268, -20), new(330, -64), new(370, 21));
        Fill(0xFF10354A, new(-175, -12), new(-124, -18), new(-107, -47), new(-31, -75), new(-65, -37),
            new(-97, -33), new(-133, -3));
        Fill(0xFF174459, new(-211, 4), new(-170, -7), new(-129, -6), new(-196, 9));
        Fill(0xFF133444, new(-43, -52), new(-5, -75), new(48, -69), new(12, -58));
        for (var i = 0; i < 32; i++)
        {
            var px = R(90, 189);
            var py = -61 + (px - 90) * .27f;
            Fill(0xFF081F32, new(px - 6, py + 10), new(px, py - R(14, 56)), new(px + 7, py + 10));
        }
        Box(12, -108, 66, 37, 0xFF13273B);
        Fill(0xFF081A30, new(3, -103), new(24, -124), new(66, -124), new(84, -103));
        for (var i = 0; i < 4; i++)
        {
            Box(25 + i * 13, -98, 6, 10, 0xFFFFBD73);
            Aura(28 + i * 13, -93, 22, 19, 0x62FF963A);
        }
        Fill(0xFF153147, new(-26, -78), new(-13, -208), new(12, -208), new(24, -78));
        Fill(0xFFFFD68E, new(-26, -78), new(-13, -208), new(-5, -208), new(-12, -78));
        Fill(0xFFE57E59, new(-19, -149), new(-17, -174), new(-7, -174), new(-9, -149));
        for (var i = 0; i < 3; i++)
        {
            Box(0, -175 + i * 35, 4, 10, 0xFFFFDC96);
        }
        Box(-21, -209, 42, 6, 0xFF0C223A);
        Box(-16, -237, 32, 28, 0xFF14283C);
        Box(-12, -232, 24, 20, 0xFFFFDA72);
        Fill(0xFF0C2337, new(-22, -236), new(0, -254), new(22, -236));
        Line(0, -254, 0, -268, 1.7f, 0xFF143047);
        Fill(0x35FFF3A7, new(-3, -227), new(-630, -301), new(-765, -218), new(-4, -216));
        Aura(0, -221, 116, 116, 0x78FFD17D);
        Aura(0, -221, 52, 43, 0xF5FFB75A);
        Star(0, -221, 19, 0xFFFFFADB);
        for (var i = 0; i < 430; i++)
        {
            var height = R(21, 180);
            var px = R(-181, 293);
            var color = MathF.Abs(px) < 17 && i % 2 == 0 ? 0xB8FFBB61u : 0x58071026u;
            Line(px, height, px + R(3, 86), height, R(1, 5), color);
        }
        canvas.Restore();
    }

    private void City(float horizon)
    {
        for (var row = 0; row < 3; row++)
        {
            for (var x = -7f; x < w; x += R(14, 50))
            {
                var height = R(26, 146) * (1 - row * .19f);
                height += MathF.Abs(x - 1170) / 20;
                if (x is > 1490 and < 1850 || x is > 780 and < 995)
                {
                    height *= R(1.3f, 2.5f);
                }
                var width = R(19, 63);
                var color = row == 0 ? 0xFF7A4B6Bu : row == 1 ? 0xFF473353u : 0xFF272441u;
                var top = horizon - height;
                Box(x, top, width, height, color);
                Box(x, top, 3, height, 0x74FFAB77);
                Box(x + 6, top - 7, width * .53f, 9, color);
                if (height > 125)
                {
                    Line(x + 12, top, x + 12, top - 26, 1, color);
                    Dot(x + 12, top - 26, 1.7f, 0xFFFF795B);
                }
                for (var px = x + 8; px < x + width - 3; px += 7)
                {
                    for (var py = top + 6; py < horizon - 8; py += 10)
                    {
                        if (R(0, 1) < .32f)
                        {
                            Box(px, py, 3.5f, 5, R(0, 1) > .4f ? 0xE4FFD080 : 0x8FE59DCE);
                        }
                    }
                }
            }
        }
    }

    private void Rain(float horizon)
    {
        for (var i = 0; i < 1400; i++)
        {
            var px = R(0, w);
            var py = R(0, h);
            var length = R(6, 52);
            Line(px, py, px - length * .21f, py + length, .72f, i % 7 == 0 ? 0x49E9E9FAu : 0x22F8CDFFu);
        }
        for (var i = 0; i < 165; i++)
        {
            var radius = R(4, 64);
            canvas.DrawOval(R(10, w), R(horizon + 28, h), radius, radius * .09f, Paint(0x45ECB0AF, .86f));
        }
    }
}
