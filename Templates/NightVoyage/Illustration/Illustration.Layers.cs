using SkiaSharp;

namespace NightVoyage;

internal sealed partial class Illustration
{
    private void Birds(float x, float y)
    {
        for (var i = 0; i < 9; i++)
        {
            var px = x + i * 32;
            var py = y - MathF.Abs(i - 4) * 15 + R(-23, 22);
            var size = R(6, 17);
            using var bird = new SKPath();
            bird.MoveTo(px - size, py - size * .45f);
            bird.QuadTo(px - size * .1f, py - size * .31f, px, py);
            bird.QuadTo(px + size * .47f, py - size * .46f, px + size, py - size * .23f);
            bird.QuadTo(px + size * .27f, py - size * .18f, px, py + size * .24f);
            bird.QuadTo(px - size * .34f, py - size * .13f, px - size, py - size * .45f);
            canvas.DrawPath(bird, Paint(0xDD183850));
        }
    }

    private void Sparks()
    {
        for (var i = 0; i < 460; i++)
        {
            var x = R(0, w);
            var y = R(0, h);
            var size = R(.75f, 3.25f);
            var color = i % 3 == 0 ? 0xFFFFBF7Fu : 0xB9BFEEE5u;
            if (i % 6 == 0)
            {
                Star(x, y, size * 3.5f, color);
            }
            else
            {
                Dot(x, y, size * .56f, color);
                Aura(x, y, size * 4, size * 4, 0x40FFF5C6);
            }
        }
    }

    private void Boat()
    {
        for (var i = 0; i < 520; i++)
        {
            var x = R(84, 374);
            var y = R(268, 349);
            var d = MathF.Abs(233 - x) * .37f + y - 269;
            var alpha = (uint)Math.Max(0, 170 - d * 1.39f);
            var shade = i % 6 == 0 ? 0xFFB15Au : 0x061120u;
            Line(x - 8, y, x + R(2, 51), y, R(.9f, 4.5f), alpha << 24 | shade);
        }
        for (var i = 0; i < 42; i++)
        {
            var y = R(254, 282);
            var x = R(16, 410);
            Line(x, y, x + R(2, 35), y, R(.65f, 2), 0xB1FFF3D8);
        }
        canvas.Save();
        canvas.Translate(230, 239);
        Line(-102, 6, -4, -206, 1.8f, 0xFF17263A);
        Line(111, 0, -4, -204, 2, 0xFF17263A);
        Line(-4, 4, -4, -222, 5.5f, 0xFF0B2130);
        Fill(0xFFFF7D47, new(-4, -221), new(50, -208), new(-4, -198));
        using var mainsail = new SKPath();
        mainsail.MoveTo(5, -195);
        mainsail.QuadTo(97, -99, 88, -37);
        mainsail.QuadTo(30, -47, 5, -21);
        mainsail.Close();
        canvas.Save();
        canvas.ClipPath(mainsail, antialias: true);
        Fade(new(0, -198, 106, -18), 0xFFFFF2C6, 0xFFFFC372, 0xFFE86A3A, 0xFF9E4236);
        for (var i = 0; i < 9; i++)
        {
            Line(5, -180 + i * 19, 96, -140 + i * 13, 2, 0x6C9C473B);
        }
        Fill(0x46FFE2A3, new(6, -176), new(23, -28), new(6, -26));
        canvas.Restore();
        using var headsail = new SKPath();
        headsail.MoveTo(-12, -171);
        headsail.QuadTo(-78, -94, -88, -14);
        headsail.QuadTo(-63, -36, -12, -38);
        headsail.Close();
        canvas.Save();
        canvas.ClipPath(headsail, antialias: true);
        Fade(new(-93, -175, -5, -11), 0xFFFFFCE5, 0xFFFFE7B0, 0xFFFBA95E);
        Fill(0x51FFFFFF, new(-9, -169), new(-62, -26), new(-87, -12));
        canvas.Restore();
        Fill(0xFF0D2131, new(-141, -7), new(-43, 1), new(53, -2), new(135, -16),
            new(106, 7), new(87, 23), new(-96, 23), new(-121, 10));
        Fill(0xFF244557, new(-96, 8), new(84, 4), new(-12, 14));
        Fill(0xFF263442, new(-68, 1), new(-60, -18), new(27, -21), new(41, 1));
        Line(-75, -17, 33, -22, 5, 0xFF092231);
        for (var i = 0; i < 6; i++)
        {
            Box(-55 + i * 14, -13 - i * .6f, 10, 10, 0xFFFFE588);
            Aura(-49 + i * 14, -9, 24, 19, 0x88FF943E);
        }
        Line(-111, 0, -111, -23, 2.2f, 0xFF182736);
        Star(-111, -23, 9, 0xFFFFDF84);
        Aura(-111, -23, 32, 31, 0xB8FF9744);
        canvas.Restore();
    }
}
