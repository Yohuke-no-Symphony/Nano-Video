using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed class MaterialLookup : IDisposable
{
    private readonly uint[]? colors;
    private readonly Keyframe[]? keys;

    public MaterialLookup(string name, uint[]? colors, Keyframe[]? keys)
    {
        this.colors = colors?.ToArray();
        this.keys = keys?.ToArray();
        Image = Render(name, this.colors, this.keys);
    }

    public SKImage Image { get; }

    public bool Matches(uint[]? palette, Keyframe[]? curve) =>
        colors is not null ? palette is not null && colors.AsSpan().SequenceEqual(palette) :
        curve is not null && keys.AsSpan().SequenceEqual(curve);

    private static SKImage Render(string name, uint[]? colors, Keyframe[]? keys)
    {
        const int WIDTH = 256;
        using var bitmap = new SKBitmap(WIDTH, 1, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (colors is not null)
        {
            if (colors.Length < 2)
            {
                throw new InvalidDataException(name);
            }
            using var canvas = new SKCanvas(bitmap);
            using var shader = SKShader.CreateLinearGradient(new(.5f, 0), new(WIDTH - .5f, 0),
                colors.Select(c => new SKColor(c)).ToArray(), SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawPaint(paint);
        }
        else
        {
            var curve = new AnimationCurve(name, keys ?? [new(0, 0), new(1, 1)]);
            if (curve.Keys.Length == 0 || curve.Keys.Any(k => !k.IsValid || k.IsVector) ||
                curve.Keys.Zip(curve.Keys.Skip(1)).Any(pair => pair.First.Time >= pair.Second.Time))
            {
                throw new InvalidDataException(name);
            }
            for (var i = 0; i < WIDTH; i++)
            {
                var value = (byte)Math.Round(Math.Clamp(curve.Evaluate(i / (WIDTH - 1d)), 0, 1) * 255);
                bitmap.SetPixel(i, 0, new(value, value, value));
            }
        }
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }

    public void Dispose() => Image.Dispose();
}
