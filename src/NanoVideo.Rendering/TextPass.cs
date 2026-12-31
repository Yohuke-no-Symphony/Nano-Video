using System.Runtime.InteropServices;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>Lays text out inside the specified box and reveals it by grapheme cluster.</summary>
public static class TextPass
{
    /// <summary>Splits Unicode text into text elements, keeping combining characters together.</summary>
    public static string[] Elements(string value)
    {
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(value.ReplaceLineEndings("\n"));
        var result = new List<string>();
        while (elements.MoveNext())
        {
            result.Add(elements.GetTextElement());
        }
        return [.. result];
    }

    /// <summary>Check references and glyph coverage without generating weighted outlines or drawing.</summary>
    public static FontIssue[] Inspect(TextLayer text, Func<Guid, string?>? fontPath = null)
    {
        List<FontIssue> issues = [];
        using var fonts = new FontResolver(fontPath, issues.Add);
        Inspect(text, fonts);
        return [.. issues];
    }

    public static void Inspect(TextLayer text, FontResolver fonts)
    {
        using var paragraph = new TextParagraph(fonts);
        paragraph.Shape(text, inspect: true);
    }

    /// <summary>Lay out the full paragraph before changing individual glyph visibility so the remaining text stays in place.</summary>
    public static void Draw(SKCanvas canvas, SKRect box, TextLayer text, Func<Guid, string?>? fontPath = null,
        SKSize? frameSize = null, Func<int, GlyphTransform>? motion = null, FontResolver? fonts = null,
        Func<int, GlyphTransform>? timing = null) =>
        DrawCore(canvas, box, text, fontPath, frameSize, motion, fonts, timing, null);

    /// <summary>Renders unfiltered logical cue IDs and coverage, or a white mask for a selected cue (-1 for all).</summary>
    public static SKImage CueMap(SKSizeI raster, SKSizeI size, SKRect box, TextLayer text, TextTimingSnapshot snapshot,
        Func<int, GlyphTransform>? motion = null, FontResolver? fonts = null, Func<int, GlyphTransform>? timing = null,
        SKMatrix? transform = null, float opacity = 1, LayerMask? mask = null, int? selection = null)
    {
        using var result = new SKBitmap(new SKImageInfo(raster.Width, raster.Height, SKColorType.RgbaF32, SKAlphaType.Premul));
        using var alpha = new SKBitmap(new SKImageInfo(raster.Width, raster.Height, SKColorType.Alpha8, SKAlphaType.Premul));
        using var colors = result.PeekPixels();
        using var scratch = alpha.PeekPixels();
        var stride = alpha.RowBytes;
        using var canvas = new SKCanvas(alpha);
        canvas.Scale((float)raster.Width / size.Width, (float)raster.Height / size.Height);
        if (transform.HasValue)
        {
            canvas.Concat(transform.Value);
        }
        DrawCore(canvas, box, text, null, new(size.Width, size.Height), motion, fonts, timing, Composite);
        if (mask is { Disabled: false })
        {
            canvas.Clear(SKColors.Transparent);
            ShapePass.Mask(canvas, box, mask, c => c.Clear(SKColors.White));
            var data = MemoryMarshal.Cast<byte, float>(colors.GetPixelSpan());
            var coverage = scratch.GetPixelSpan<byte>();
            for (var y = 0; y < raster.Height; y++)
            {
                for (var x = 0; x < raster.Width; x++)
                {
                    var offset = (y * raster.Width + x) * 4;
                    var factor = coverage[y * stride + x] / 255f;
                    if (selection.HasValue || factor == 0)
                    {
                        data[offset] *= factor;
                        data[offset + 2] *= factor;
                        data[offset + 3] *= factor;
                    }
                    data[offset + 1] *= factor;
                }
            }
        }
        result.SetImmutable();
        return SKImage.FromBitmap(result);

        // Use an alpha-only scratch surface and resolve ownership in paint order. Blending numeric IDs
        // directly would synthesize unrelated cue indices on overlapping antialiased edges.
        void Composite(int sourceOffset, SKRect bounds)
        {
            var index = snapshot.FindByOffset(sourceOffset)?.Index ?? -1;
            var data = MemoryMarshal.Cast<byte, float>(colors.GetPixelSpan());
            var coverage = scratch.GetPixelSpan<byte>();
            var left = Math.Max(0, (int)Math.Floor(bounds.Left) - 1);
            var top = Math.Max(0, (int)Math.Floor(bounds.Top) - 1);
            var right = Math.Min(raster.Width, (int)Math.Ceiling(bounds.Right) + 1);
            var bottom = Math.Min(raster.Height, (int)Math.Ceiling(bounds.Bottom) + 1);
            for (var y = top; y < bottom; y++)
            {
                for (var x = left; x < right; x++)
                {
                    ref var pixel = ref coverage[y * stride + x];
                    if (pixel == 0)
                    {
                        continue;
                    }
                    var offset = (y * raster.Width + x) * 4;
                    var a = pixel / 255f;
                    pixel = 0;
                    var matched = index >= 0 && (!selection.HasValue || selection == -1 || selection == index);
                    var previous = selection.HasValue || data[offset] == index + 1 ? data[offset + 1] : 0;
                    var value = matched ? opacity * a + (1 - a) * previous : 0;
                    data[offset] = selection.HasValue ? value : index + 1;
                    data[offset + 1] = value;
                    data[offset + 2] = selection.HasValue ? value : 0;
                    data[offset + 3] = selection.HasValue ? value : 1;
                }
            }
        }
    }

    private static void DrawCore(SKCanvas canvas, SKRect box, TextLayer text, Func<Guid, string?>? fontPath,
        SKSize? frameSize, Func<int, GlyphTransform>? motion, FontResolver? fonts,
        Func<int, GlyphTransform>? timing, Action<int, SKRect>? composite)
    {
        if (text.Reveal <= 0 || box.IsEmpty || string.IsNullOrEmpty(text.Content))
        {
            return;
        }
        var frame = frameSize ?? new SKSize(canvas.DeviceClipBounds.Width, canvas.DeviceClipBounds.Height);
        var reference = ReferenceScale(text, frame);
        box.Left += (float)text.MarginLeft * reference;
        box.Right -= (float)text.MarginRight * reference;
        box.Top += (float)text.MarginVertical * reference;
        box.Bottom -= (float)text.MarginVertical * reference;
        if (box.IsEmpty || !(reference > 0))
        {
            return;
        }
        using var local = fonts is null ? new FontResolver(fontPath) : null;
        using var paragraph = new TextParagraph(fonts ?? local!);
        paragraph.Shape(text);
        if (paragraph.Clusters.Count == 0)
        {
            return;
        }
        List<TextLine> Layout(float scale) => TextLine.Wrap(paragraph.Clusters, box.Width / scale,
            text.WrapMode, Math.Max((float)text.LineHeight, .01f));
        bool Fits(List<TextLine> lines, float scale) =>
            TextLine.Height(lines) * scale <= box.Height && lines.All(line => line.Width * scale <= box.Width);

        var scale = reference;
        var lines = Layout(scale);
        if (text.ShrinkToFit && !Fits(lines, scale))
        {
            var low = 0f;
            var high = scale;
            for (var i = 0; i < 16; i++)
            {
                var candidate = (low + high) / 2;
                if (Fits(Layout(candidate), candidate))
                {
                    low = candidate;
                }
                else
                {
                    high = candidate;
                }
            }
            scale = low > 0 ? low : high;
            lines = Layout(scale);
        }
        using var restore = new SKAutoCanvasRestore(canvas);
        canvas.Translate(box.Left, box.Top);
        canvas.Scale(scale);
        var available = box.Height / scale - TextLine.Height(lines);
        var top = text.VerticalAlignment switch { 0 => 0, 2 => available, _ => available / 2 };
        var center = top + (lines[0].Ascent + lines[0].Descent) / 2;
        var positions = new List<(TextCluster Cluster, float X, float Y, float Opacity, GlyphTransform Pose)>();
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            if (lineIndex > 0)
            {
                center += (lines[lineIndex - 1].Advance + line.Advance) / 2;
            }
            var baseline = center + (line.Ascent - line.Descent) / 2;
            var remaining = box.Width / scale - line.Width;
            var x = text.Alignment switch { ParagraphAlign.Left => 0, ParagraphAlign.Right => remaining, _ => remaining / 2 };
            foreach (var glyph in line.Glyphs)
            {
                var fraction = Math.Clamp((text.Reveal * (paragraph.Clusters.Count + 2) - glyph.Order) / 3, 0, 1);
                if (fraction > 0)
                {
                    var opacity = (float)(fraction * fraction * (3 - 2 * fraction));
                    var pose = motion?.Invoke(glyph.Order) ?? GlyphTransform.Identity;
                    if (timing is not null)
                    {
                        var cue = timing(glyph.SourceOffset);
                        pose = new(pose.Offset + cue.Offset, pose.Rotation + cue.Rotation, pose.Scale * cue.Scale,
                            pose.Opacity * cue.Opacity);
                    }
                    positions.Add((glyph, x, baseline + (float)text.Rise * (1 - opacity),
                        opacity * (float)pose.Opacity, pose));
                }
                x += glyph.Width + glyph.Tracking;
            }
        }

        using var paint = new SKPaint { IsAntialias = true, StrokeJoin = SKStrokeJoin.Round };
        var filters = new Dictionary<float, SKMaskFilter>();
        try
        {
            // Draw all shadows and outlines first so later strokes cannot obscure earlier glyph fills.
            foreach (var (glyph, x, y, opacity, pose) in positions)
            {
                var style = glyph.Style;
                Paint(glyph, pose, x, y, x + (float)style.ShadowOffset.X, y + (float)style.ShadowOffset.Y,
                    opacity, style.ShadowColor, style.ShadowBlur, 0);
            }
            foreach (var (glyph, x, y, opacity, pose) in positions)
            {
                var style = glyph.Style;
                if (style.OutlineWidth > 0)
                {
                    Paint(glyph, pose, x, y, x, y, opacity, style.Outline, style.OutlineBlur, (float)style.OutlineWidth);
                }
            }
            foreach (var (glyph, x, y, opacity, pose) in positions)
            {
                Paint(glyph, pose, x, y, x, y, opacity, glyph.Style.Color, glyph.Style.FillBlur, 0);
            }
        }
        finally
        {
            paint.MaskFilter = null;
            foreach (var filter in filters.Values)
            {
                filter.Dispose();
            }
        }

        void Paint(TextCluster cluster, GlyphTransform pose, float originX, float originY, float x, float y, float opacity,
            uint color, double blur, float outline)
        {
            var tint = new SKColor(color);
            if (tint.Alpha == 0 || cluster.Blob is null)
            {
                return;
            }
            using var state = pose == GlyphTransform.Identity ? null : new SKAutoCanvasRestore(canvas);
            if (state is not null)
            {
                var anchorX = originX + cluster.Width / 2;
                var anchorY = originY + (cluster.Font.Metrics.Ascent + cluster.Font.Metrics.Descent) / 2;
                canvas.Translate(anchorX + (float)pose.Offset.X, anchorY + (float)pose.Offset.Y);
                canvas.RotateDegrees((float)pose.Rotation);
                canvas.Scale((float)pose.Scale.X, (float)pose.Scale.Y);
                canvas.Translate(-anchorX, -anchorY);
            }
            var sigma = (float)blur;
            if (sigma > 0 && !filters.ContainsKey(sigma))
            {
                filters[sigma] = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
            }
            paint.MaskFilter = filters.GetValueOrDefault(sigma);
            paint.Color = tint.WithAlpha((byte)Math.Round(tint.Alpha * opacity));
            paint.Style = outline > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
            paint.StrokeWidth = outline * 2;
            canvas.DrawText(cluster.Blob, x, y, paint);
            var metrics = cluster.Font.Metrics;
            var thickness = Math.Max(1, metrics.UnderlineThickness ?? cluster.Font.Size / 18);
            var length = Math.Max(0, cluster.Width + cluster.Tracking);
            if (cluster.Style.Underline)
            {
                canvas.DrawRect(x, y + (metrics.UnderlinePosition ?? cluster.Font.Size / 12), length, thickness, paint);
            }
            if (cluster.Style.Strike)
            {
                canvas.DrawRect(x, y + (metrics.StrikeoutPosition ?? -cluster.Font.Size / 3), length, thickness, paint);
            }
            if (composite is not null)
            {
                var bounds = cluster.Blob.Bounds;
                bounds.Offset(x, y);
                bounds.Union(new SKRect(x, y + metrics.Ascent - thickness, x + length, y + metrics.Descent + thickness));
                var padding = outline + sigma * 4 + 2;
                bounds.Inflate(padding, padding);
                composite(cluster.SourceOffset, canvas.TotalMatrix.MapRect(bounds));
            }
        }
    }

    private static float ReferenceScale(TextStyle text, SKSize frame)
    {
        var x = text.ReferenceWidth > 0 ? frame.Width / text.ReferenceWidth : 1;
        var y = text.ReferenceHeight > 0 ? frame.Height / text.ReferenceHeight : 1;
        var match = Math.Clamp(text.Match, 0, 1);
        return (float)(text.ReferenceWidth <= 0 ? y : text.ReferenceHeight <= 0 ? x :
            Math.Pow(x, 1 - match) * Math.Pow(y, match));
    }
}
