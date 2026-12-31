using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class TextPassTests
{
    [Fact]
    public void CueOffsetsFollowSourceAcrossNewlinesTabsAndCombiningMarks()
    {
        using var bitmap = new SKBitmap(400, 200);
        using var canvas = new SKCanvas(bitmap);
        var offsets = new List<int>();
        TextPass.Draw(canvas, new(0, 0, 400, 200), new("a\u0301\r\n\tBC") { FontSize = 28 }, timing: offset =>
        {
            offsets.Add(offset);
            return GlyphTransform.Identity with { Opacity = offset == 6 ? 1 : 0 };
        });
        Assert.Contains(0, offsets);
        Assert.Contains(5, offsets);
        Assert.Contains(6, offsets);
        Assert.DoesNotContain(1, offsets);
        Assert.True(Bounds(bitmap).Width > 0);
    }

    [Fact]
    public void ProjectVariableFontsUseTheRequestedWeightAndIgnoreSystemNames()
    {
        var layer = new TextLayer("片头 Aa") { FontAssetId = DefaultFonts.SansId, FontSize = 42 };
        using var normal = Render(layer, fontPath: DefaultFonts.PathFor);
        using var medium = Render(layer with { Weight = 550 }, fontPath: DefaultFonts.PathFor);
        using var bold = Render(layer with { Bold = true }, fontPath: DefaultFonts.PathFor);
        using var named = Render(layer with { FontAssetId = null, Family = "Times New Roman" });
        Assert.NotEqual(normal.Bytes, medium.Bytes);
        Assert.NotEqual(medium.Bytes, bold.Bytes);
        Assert.Equal(normal.Bytes, named.Bytes);
    }

    [Fact]
    public void RunsAddressUtf16GraphemesAcrossCrLf()
    {
        var source = new TextLayer("A\u0301\r\nB") { Color = 0xFFFF0000, FontSize = 26, Alignment = ParagraphAlign.Left };
        var styled = TextStyles.Change(source, new() { Color = 0xFF00FF00, FontSize = 45, Underline = true },
            ["Color", "FontSize", "Underline"], 4, 5);
        using var bitmap = Render(styled);
        var red = Bounds(bitmap, color => color.Red > 200 && color.Green == 0 && color.Alpha > 64);
        var green = Bounds(bitmap, color => color.Green > 200 && color.Red == 0 && color.Alpha > 64);
        Assert.True(red.Height > 0 && red.Bottom < green.Top);
        Assert.True(green.Width > red.Width);
        Assert.Equal(["A\u0301", "\n", "B"], TextPass.Elements(source.Content));
    }

    [Fact]
    public void ReferenceResolutionUsesFrameAndMarginsFollowTheSameScale()
    {
        var layer = new TextLayer("Ab") { FontSize = 22, Alignment = ParagraphAlign.Left, VerticalAlignment = 0,
            MarginLeft = 10, MarginVertical = 5, ReferenceWidth = 200, ReferenceHeight = 100, Match = 0 };
        using var normal = Render(layer, new(200, 100));
        using var large = Render(layer, new(400, 100));
        using var tall = Render(layer with { Match = 1 }, new(400, 100));
        var a = Bounds(normal);
        var b = Bounds(large);
        Assert.True(b.Left > a.Left + 6 && b.Width > a.Width * 1.6);
        Assert.Equal(normal.Bytes, tall.Bytes);
    }

    [Fact]
    public void OutlineShadowAndDecorationsContributeSeparateInk()
    {
        var style = new TextLayer("Hi") { FontSize = 40, Color = 0xFFFFFFFF, Outline = 0xFFFF0000,
            OutlineWidth = 3, ShadowColor = 0xFF0000FF, ShadowOffset = new(20, 14), ShadowBlur = 1 };
        using var bitmap = Render(style);
        var outline = Bounds(bitmap, color => color.Red > 200 && color.Blue < 100 && color.Alpha > 80);
        var shadow = Bounds(bitmap, color => color.Blue > 200 && color.Red < 100 && color.Alpha > 80);
        Assert.True(outline.Width > 0 && shadow.Width > 0 && shadow.Left > outline.Left);
        using var decorated = Render(style with { Underline = true, Strike = true, Italic = true, OutlineBlur = 1, FillBlur = 1 });
        Assert.NotEqual(bitmap.Bytes, decorated.Bytes);
    }

    [Fact]
    public void ManualWrappingKeepsOneLineAndShrinkToFitIsOptional()
    {
        var layer = new TextLayer("one two three four") { FontSize = 26, WrapMode = 0, Alignment = ParagraphAlign.Left };
        var box = new SKRect(0, 0, 100, 140);
        using var manual = Render(layer, box: box);
        using var automatic = Render(layer with { WrapMode = 1 }, box: box);
        using var fitted = Render(layer with { ShrinkToFit = true }, box: box);
        Assert.True(Bounds(manual).Width > box.Width);
        Assert.True(Bounds(automatic).Height > Bounds(manual).Height);
        Assert.True(Bounds(fitted).Width <= box.Width + 1);
        Assert.True(Bounds(fitted).Height < Bounds(manual).Height);
    }

    [Fact]
    public void MissingProjectFontStillRendersAndRevealIsStable()
    {
        Guid? requested = null;
        var layer = new TextLayer("fi سلام 月") { FontSize = 26, FontAssetId = Guid.NewGuid(), Reveal = .45 };
        using var bitmap = Render(layer, fontPath: id =>
        {
            requested = id;
            return null;
        });
        Assert.Equal(layer.FontAssetId, requested);
        Assert.True(Bounds(bitmap).Width > 0);
        using var replay = Render(layer);
        Assert.Equal(bitmap.Bytes, replay.Bytes);
    }

    private static SKBitmap Render(TextLayer layer, SKSize? frame = null, SKRect? box = null, Func<Guid, string?>? fontPath = null)
    {
        var bitmap = new SKBitmap(340, 150);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        TextPass.Draw(canvas, box ?? new SKRect(0, 0, bitmap.Width, bitmap.Height), layer, fontPath, frame);
        return bitmap;
    }

    private static SKRectI Bounds(SKBitmap bitmap, Func<SKColor, bool>? check = null)
    {
        var left = bitmap.Width;
        var right = 0;
        var top = bitmap.Height;
        var bottom = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (check?.Invoke(pixel) ?? pixel.Alpha > 0)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x + 1);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y + 1);
                }
            }
        }
        return new(left, top, right, bottom);
    }
}
