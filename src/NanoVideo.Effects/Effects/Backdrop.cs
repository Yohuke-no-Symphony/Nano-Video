using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Rendering.Effects;
using NanoVideo.Localization;
using static System.MathF;
using static NanoVideo.Rendering.Effects.EffectInk;

namespace NanoVideo.Rendering;

/// <summary>Vector background driven by project time and audio. Frames evaluate independently so seeking requires no particle history.</summary>
public sealed class Backdrop
{
    private static readonly SKColor night = new(6, 10, 26);
    private static readonly SKColor paper = new(251, 239, 209);
    private readonly SKCanvas canvas;
    private readonly SKPaint paint;
    private readonly float t;
    private readonly float level;
    private readonly SKColor a;
    private readonly SKColor b;
    private readonly float[] bands;

    public static IReadOnlyDictionary<string, string> Modes { get; } =
        new[] { "Aurora", "Sunset", "Orbit", "Prism", "Ink", "Contour" }
            .ToDictionary(key => key, key => LanguageCatalog.DefaultText("NodeBackdrop" + key));

    private Backdrop(SKCanvas canvas, SKPaint paint, VisualNode node, double time, float energy, float[] bands)
    {
        this.canvas = canvas;
        this.paint = paint;
        this.bands = bands;
        level = (float)Math.Clamp(energy * node.Gain, 0, 1);
        t = (float)time;
        a = new SKColor(node.Color).WithAlpha(255);
        var text = node.Settings.GetValueOrDefault("SecondaryColor", "#A88CFF");
        b = SKColor.TryParse(text, out var second)
            ? second.WithAlpha(255) : throw new InvalidDataException(LanguageCatalog.Format("BackdropInvalidSecondary", node.Label));
    }

    public static void Draw(SKCanvas canvas, SKSizeI size, FrameContext frame, VisualNode node,
        float energy, float motion, float[] series)
    {
        using var save = new SKAutoCanvasRestore(canvas);
        EffectViewport.Apply(canvas, size, node.Settings, cover: true);
        canvas.ClipRect(new(0, 0, 1920, 1080));
        using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        var scene = new Backdrop(canvas, paint, node, frame.TimeSeconds * motion, energy, series);
        switch (node.Settings.GetValueOrDefault("Mode", "Aurora"))
        {
            case "Aurora":
                scene.Aurora();
                break;
            case "Sunset":
                scene.Sunset();
                break;
            case "Orbit":
                scene.Orbit();
                break;
            case "Prism":
                scene.Prism();
                break;
            case "Ink":
                scene.Ink();
                break;
            case "Contour":
                scene.Contour();
                break;
            default:
                throw new InvalidDataException(LanguageCatalog.Format("BackdropInvalidMode", node.Label));
        }
    }

    private float Band(float u)
    {
        if (bands.Length == 0)
        {
            return 0;
        }
        var i = Math.Clamp(u, 0, 1) * (bands.Length - 1);
        var left = (int)i;
        var value = bands[left] + (bands[Math.Min(left + 1, bands.Length - 1)] - bands[left]) * (i - left);
        return Sqrt(Math.Clamp(Abs(value), 0, 1));
    }

    private static float Noise(int index)
    {
        var x = unchecked((uint)index * 747796405u + 2891336453u);
        x = unchecked(((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u);
        return ((x >> 22) ^ x) / (float)uint.MaxValue;
    }

    private void Fill(SKColor color)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = color;
    }

    private void Stroke(SKColor color, float width)
    {
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = width;
        paint.Color = color;
    }

    private void Sky(SKColor top, SKColor middle, SKColor bottom, float horizon)
    {
        using var gradient = SKShader.CreateLinearGradient(new(0, 0), new(0, 1080),
            [top, middle, bottom], [0, horizon, 1], SKShaderTileMode.Clamp);
        Fill(SKColors.White);
        paint.Shader = gradient;
        canvas.DrawRect(0, 0, 1920, 1080, paint);
        paint.Shader = null;
    }

    private void Stars(int count, float bottom)
    {
        for (var i = 1; i <= count; i++)
        {
            var x = Noise(i * 3) * 1920;
            var y = Noise(i * 3 + 1) * bottom;
            var weight = Noise(i * 3 + 2);
            var alpha = (.28f + .53f * weight) * (.75f + .25f * Sin(2 * t + i));
            Fill(Opacity(Ivory, alpha));
            canvas.DrawCircle(x, y, .45f + 1.35f * weight, paint);
            if (i % 31 == 0)
            {
                Star(canvas, x, y, 4 + weight * 6, Opacity(Ivory, alpha));
            }
        }
    }

    private void Ridge(int row, float height, float amplitude, SKColor color, bool valley)
    {
        using var path = new SKPath();
        path.MoveTo(-4, 1084);
        for (var x = -4; x <= 1924; x += 4)
        {
            var u = x / 1920f;
            var drift = t * (.007f + row * .004f);
            var peak = .28f * Sin(16 * u + 1.93f * row + drift) + .16f * Cos(37 * u + row * 3.8f - drift);
            peak += .07f * Sin(105 * u + row) + .05f * Sin(203 * u) + .043f * Noise(x + 357 * row);
            if (valley)
            {
                peak = (-1.3f + peak) * Abs(2 * u - 1);
            }
            path.LineTo(x, height + amplitude * peak);
        }
        path.LineTo(1924, 1084);
        path.Close();
        Fill(color);
        canvas.DrawPath(path, paint);
    }

    private void Aurora()
    {
        Sky(night, Mix(night, a, .5f), night, .61f);
        Glow(canvas, 530, 270, 1900, 1020, Opacity(b, .36f));
        Stars(500, 620);
        for (var j = 0; j < 2; j++)
        {
            var tint = j == 0 ? b : a;
            using var shader = SKShader.CreateLinearGradient(new(0, 0), new(0, 1),
                [Opacity(tint, 0), Opacity(tint, .24f), Opacity(tint, .9f), Opacity(Ivory, .53f), Opacity(tint, 0)],
                [0, .55f, .90f, .97f, 1], SKShaderTileMode.Clamp);
            Fill(SKColors.White);
            paint.Shader = shader;
            paint.BlendMode = SKBlendMode.Plus;
            for (var x = -200; x < 2040; x += 6)
            {
                var u = x / 1920f;
                var wave = Sin(6 * u + j * 1.4f + .35f * t) * 99 + 64 * Sin(15 * u - .24f * t + j);
                var h = 238 + 72 * Noise(x + j) + 168 * Band(u) + 90 * level;
                using var save = new SKAutoCanvasRestore(canvas);
                canvas.Translate(x, 346 + j * 112 + wave - h);
                canvas.Skew(.18f * Cos(u * 7 + .13f * t), 0);
                canvas.Scale(1, h);
                paint.Color = Opacity(SKColors.White, .27f + .27f * Noise(x));
                canvas.DrawRect(0, 0, 7, 1, paint);
            }
            paint.Shader = null;
            paint.BlendMode = SKBlendMode.SrcOver;
        }
        for (var i = 0; i < 5; i++)
        {
            Ridge(i, 617 + i * 47, 214 + i * 18, Mix(night, a, .32f - i * .077f), true);
        }
    }

    private void Sunset()
    {
        Sky(Mix(night, b, .16f), Mix(a, b, .63f), night, .62f);
        Stars(155, 325);
        Glow(canvas, 960, 450, 1560, 1120, Opacity(a, .57f + .27f * level));
        using (var save = new SKAutoCanvasRestore(canvas))
        {
            var radius = 252 + 18 * level;
            canvas.ClipRoundRect(new SKRoundRect(new(960 - radius, 387 - radius, 960 + radius, 387 + radius), radius), antialias: true);
            using var sun = SKShader.CreateLinearGradient(new(0, 118), new(0, 648),
                [Mix(a, Ivory, .44f), a, b], [.02f, .39f, 1], SKShaderTileMode.Clamp);
            Fill(SKColors.White);
            paint.Shader = sun;
            canvas.DrawRect(650, 91, 620, 242, paint);
            for (var i = 0; i < 13; i++)
            {
                canvas.DrawRect(650, 334 + 25 * i, 620, 23 - 1.4f * i + Band(i / 12f), paint);
            }
            paint.Shader = null;
        }
        for (var i = 0; i < 4; i++)
        {
            Ridge(i, 638 + i * 12, 246 - i * 21, Mix(night, b, .48f - .14f * i), true);
        }
        Fill(night);
        canvas.DrawRect(0, 661, 1920, 420, paint);
        Glow(canvas, 960, 661, 2100, 285, Opacity(b, .52f));
        for (var i = -35; i <= 35; i++)
        {
            Stroke(Opacity(b, .54f), 1.55f);
            canvas.DrawLine(960 + i * 25, 661, 960 + i * 313, 1080, paint);
        }
        for (var i = 0; i < 16; i++)
        {
            var d = (i + t * .7f - Floor(t * .7f)) / 16;
            var y = 661 + 480 * d * d * d;
            Stroke(Opacity(Mix(a, b, .68f), .34f + d * .53f), 1 + d * 1.6f);
            canvas.DrawLine(0, y, 1920, y, paint);
        }
    }

    private void Orbit()
    {
        Sky(night, Mix(night, b, .18f), night, .5f);
        Glow(canvas, 960, 540, 1870, 1330, Opacity(a, .28f));
        Stars(820, 1080);
        canvas.Translate(960, 540);
        for (var i = 0; i < 6; i++)
        {
            using var save = new SKAutoCanvasRestore(canvas);
            canvas.RotateDegrees(-37 + 14 * i + 3 * Sin(.24f * t));
            var radius = 457 + 70 * i;
            var h = 108 + 32 * i;
            var color = Mix(b, a, i / 5f);
            Stroke(Opacity(color, .22f + .4f * Band(i / 6f)), 1.3f);
            canvas.DrawOval(0, 0, radius, h, paint);
            var angle = i * 2.39f + t * (.16f + .067f * i);
            var x = radius * Cos(angle);
            var y = h * Sin(angle);
            Glow(canvas, x, y, 72, 72, Opacity(color, .9f));
            Fill(Ivory);
            canvas.DrawCircle(x, y, 4.5f + 3 * level, paint);
        }
        var r = 172 + 18 * level;
        Glow(canvas, 0, 0, 975, 975, Opacity(a, .84f));
        Stroke(Opacity(Ivory, .86f), 3);
        canvas.DrawCircle(0, 0, r, paint);
        Fill(night);
        canvas.DrawCircle(-4, 3, r - 1, paint);
        Glow(canvas, r * .68f, -r * .73f, 202, 146, a);
        Star(canvas, r * .68f, -r * .73f, 27, Ivory);
    }

    private void Prism()
    {
        Sky(night, Mix(night, b, .17f), night, .51f);
        Glow(canvas, 960, 540, 1500, 1000, Opacity(a, .27f));
        canvas.Translate(960, 540);
        using var triangle = new SKPath();
        triangle.MoveTo(0, -1);
        triangle.LineTo(.8660254f, .5f);
        triangle.LineTo(-.8660254f, .5f);
        triangle.Close();
        paint.StrokeJoin = SKStrokeJoin.Round;
        var phase = t * .68f - Floor(t * .68f);
        for (var i = 0; i < 24; i++)
        {
            using var save = new SKAutoCanvasRestore(canvas);
            var d = (i + phase) / 24;
            var size = 57 * Pow(30, d) * (1 + .05f * level);
            var tint = Mix(a, b, .5f + .5f * Sin(d * 8 - t * .43f));
            var alpha = Math.Clamp(3 * d, 0, 1) * (.64f + .36f * Band(d));
            canvas.RotateDegrees(108 * d + 13 * Sin(t * .46f + d * 5) + t * 8);
            canvas.Scale(size);
            Stroke(Opacity(tint, alpha * .14f), .022f);
            canvas.DrawPath(triangle, paint);
            Stroke(Opacity(tint, alpha), .0035f + .0007f * level);
            canvas.DrawPath(triangle, paint);
            Stroke(Opacity(Ivory, .9f * alpha), .0012f);
            canvas.DrawPath(triangle, paint);
        }
    }

    private void Ink()
    {
        Sky(Mix(paper, a, .17f), paper, Mix(paper, a, .55f), .54f);
        Glow(canvas, 1230, 292, 920, 755, Opacity(b, .22f));
        Fill(b);
        canvas.DrawCircle(1230, 292, 116 + 14 * level, paint);
        for (var i = 0; i < 6; i++)
        {
            Ridge(i, 401 + 65 * i, 248 + i * 12, Mix(paper, a, .24f + i * .108f), i >= 4);
            Glow(canvas, 300 + i * 180 + 150 * Sin(t * .13f + i), 469 + 60 * i, 2320, 206, Opacity(paper, .68f));
        }
        Fill(Mix(paper, a, .16f));
        canvas.DrawRect(0, 739, 1920, 342, paint);
        for (var i = 0; i < 585; i++)
        {
            var x = 2080 * Noise(i * 4) - 85;
            var y = 739 + 345 * Noise(i * 4 + 1);
            var length = 12 + 138 * Noise(i * 4 + 2);
            var ripple = Sin(.036f * y + t * .73f + 10 * Noise(i)) * 18;
            var light = Abs(x - 1230) < 65 + 46 * Band(x / 1920);
            Stroke(Opacity(light ? b : a, .045f + .18f * Noise(i + 31)), 1 + Noise(i) * 2);
            canvas.DrawLine(x + ripple, y, x + ripple + length, y, paint);
        }
        Stroke(Opacity(a, .9f), 3);
        for (var i = 0; i < 11; i++)
        {
            var x = 406 + .074f * 1920 * Noise(i) + i * 23 + 42 * Sin(t * .16f);
            var y = 278 + 16 * Sin(i + t * .54f) - i * 7;
            var w = 9 + 6 * Noise(i * 45);
            var h = -4 + 5 * Sin(i + t * 2);
            using var wing = new SKPath();
            wing.MoveTo(x - w, y + h);
            wing.QuadTo(x - w * .4f, y - 4, x, y + 2);
            wing.QuadTo(x + w * .65f, y - 4, x + w, y + h);
            canvas.DrawPath(wing, paint);
        }
    }

    private void Contour()
    {
        Sky(night, Mix(night, a, .11f), night, .48f);
        Glow(canvas, 400, 610, 1480, 950, Opacity(a, .19f));
        Glow(canvas, 1470, 380, 1350, 940, Opacity(b, .26f));
        using var gradient = SKShader.CreateLinearGradient(new(0, 0), new(1920, 0),
            [b, a, Mix(a, Ivory, .65f), b], [0, .31f, .57f, 1], SKShaderTileMode.Clamp);
        paint.Shader = gradient;
        paint.BlendMode = SKBlendMode.Plus;
        for (var j = 0; j < 65; j++)
        {
            var d = j / 64f;
            using var path = new SKPath();
            for (var i = 0; i <= 160; i++)
            {
                var u = i / 160f;
                var x = u * 1920;
                var signal = Band(u) * (38 + 36 * level);
                var amplitude = 58 + 142 * Sin(PI * u) + signal;
                var y = 350 + 390 * d + amplitude * Sin(u * 8 + d * 4 + .55f * t);
                y += 90 * Sin(14 * u - 2 * d - .68f * t) - signal;
                if (i == 0)
                {
                    path.MoveTo(x, y);
                }
                else
                {
                    path.LineTo(x, y);
                }
            }
            Stroke(Opacity(SKColors.White, .15f + .46f * Pow(Abs(Cos(d * 7 + .75f * t)), 4)), 1.25f + .5f * level);
            canvas.DrawPath(path, paint);
        }
        paint.Shader = null;
    }
}
