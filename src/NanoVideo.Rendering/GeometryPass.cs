using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;

namespace NanoVideo.Rendering;

public static class GeometryPass
{
    public static void Draw(SKCanvas canvas, IEnumerable<DrawCommand> commands, IReadOnlyDictionary<Guid, SKImage>? images = null)
    {
        using var paint = new SKPaint { IsAntialias = true };
        foreach (var command in commands)
        {
            paint.Color = new SKColor(command.Color);
            paint.Style = command.StrokeWidth > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
            paint.StrokeWidth = command.StrokeWidth;
            paint.BlendMode = command.Additive ? SKBlendMode.Plus : SKBlendMode.SrcOver;
            using var gradient = CreateGradient(command);
            paint.Shader = gradient;
            using var save = new SKAutoCanvasRestore(canvas);
            canvas.Translate(command.X, command.Y);
            canvas.RotateDegrees(command.Rotation, command.Width / 2, command.Height / 2);
            var rect = SKRect.Create(command.Width, command.Height);
            switch (command.Shape)
            {
                case ShapeKind.Rectangle:
                    canvas.DrawRoundRect(rect, command.Radius, command.Radius, paint);
                    break;
                case ShapeKind.Line:
                    canvas.DrawLine(0, 0, command.Width, command.Height, paint);
                    break;
                case ShapeKind.Ellipse:
                    canvas.DrawOval(rect, paint);
                    break;
                case ShapeKind.Path:
                    using (var path = SKPath.ParseSvgPathData(command.Content))
                    {
                        canvas.DrawPath(path ?? throw new InvalidDataException(LanguageCatalog.Get("RenderInvalidPath")), paint);
                    }
                    break;
                case ShapeKind.Text:
                    using (var typeface = SKFontManager.Default.MatchCharacter(LanguageCatalog.DefaultText("RenderFontSample")[0]))
                    using (var font = new SKFont(typeface ?? SKTypeface.Default, command.Height))
                    {
                        canvas.DrawText(command.Content, 0, -font.Metrics.Ascent, SKTextAlign.Left, font, paint);
                    }
                    break;
                case ShapeKind.Image:
                    if (images is null || !Guid.TryParse(command.Content, out var id) || !images.TryGetValue(id, out var image))
                    {
                        throw new InvalidDataException(LanguageCatalog.Get("RenderMissingImage"));
                    }
                    canvas.DrawImage(image, rect, paint);
                    break;
                default:
                    throw new InvalidDataException(LanguageCatalog.Get("RenderUnsupportedShape"));
            }
        }
    }

    private static SKShader? CreateGradient(DrawCommand command)
    {
        if (command.Gradient is not { } gradient)
        {
            return null;
        }
        if (gradient.Colors is not { Length: >= 2 } colors || gradient.Stops is not { } stops ||
            stops.Length != colors.Length || command.Width <= 0 || command.Height <= 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("RenderInvalidGradient"));
        }
        for (var i = 0; i < stops.Length; i++)
        {
            if (!float.IsFinite(stops[i]) || stops[i] is < 0 or > 1 || (i > 0 && stops[i] <= stops[i - 1]))
            {
                throw new InvalidDataException(LanguageCatalog.Get("RenderInvalidStops"));
            }
        }
        var rx = command.Width / 2;
        var ry = command.Height / 2;
        return SKShader.CreateRadialGradient(new SKPoint(0, 0), 1, Array.ConvertAll(colors, c => new SKColor(c)),
            stops, SKShaderTileMode.Clamp, SKMatrix.CreateScaleTranslation(rx, ry, rx, ry));
    }
}
