using System.Buffers.Binary;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class FontResolverTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("{\"Style\":null}")]
    public void MissingAndDamagedStylesPreserveThePreviewAndRejectStrictRendering(string? source)
    {
        var id = Guid.NewGuid();
        var text = new TextLayer("标题") { StyleId = id, FontSize = 35 };
        ProjectResource[] resources = source is null ? [] : [new(id, "Assets/Title.nvstyle", source)];
        List<FontIssue> issues = [];
        using var preview = new FontResolver(report: issues.Add);
        Assert.Same(text, preview.Resolve(text, resources));
        var issue = Assert.Single(issues);
        Assert.True(issue.IsStyle);
        Assert.Equal(id, issue.AssetId);
        Assert.Contains(text.Content, issue.Message);
        using var strict = new FontResolver(report: error => throw new InvalidDataException(error.Message));
        var error = Assert.Throws<InvalidDataException>(() => strict.Resolve(text, resources));
        Assert.Equal(issue.Message, error.Message);
    }

    [Fact]
    public void PreparingFacesDeduplicatesWeightsAndPreservesTheRequestedFont()
    {
        var id = Guid.NewGuid();
        var lookups = 0;
        using var fonts = new FontResolver(asset =>
        {
            Assert.Equal(id, asset);
            lookups++;
            return DefaultFonts.PathFor(DefaultFonts.SansId);
        });
        var style = new TextStyle { FontAssetId = id, Weight = 700 };
        fonts.Prepare([style, style with { FontSize = 92 }, style with { Weight = 400, Bold = true }], default);
        Assert.Equal(1, lookups);
        using var first = fonts.Open(style, id, 0, false)!;
        using var second = fonts.Open(style with { FontSize = 12 }, id, 0, false)!;
        Assert.Same(first.Shaper, second.Shaper);
        Assert.Equal(700, first.Font.Typeface.FontWeight);
        Assert.Throws<OperationCanceledException>(() => fonts.Prepare([style], new(true)));
        Assert.Equal(3, lookups);
    }

    [Fact]
    public void InvalidFacesAndMissingGlyphsKeepTheOriginalReferenceAndReportOnce()
    {
        var id = Guid.NewGuid();
        var text = new TextLayer("标题\U0010FFFF\U0010FFFF") { FontAssetId = id, FaceIndex = 1 };
        var path = DefaultFonts.PathFor(DefaultFonts.SansId)!;
        Assert.True(FontResolver.IsValid(path, 0));
        Assert.False(FontResolver.IsValid(path, -1));
        Assert.False(FontResolver.IsValid(path, 1));
        var problems = TextPass.Inspect(text, key => key == id ? path : throw new InvalidOperationException());
        Assert.Equal(new FontIssue(id, 1, null, text.Content), problems[0]);
        Assert.Equal(new FontIssue(id, 1, 0x10FFFF, text.Content), problems[1]);
        Assert.Equal(2, problems.Length);
        Assert.Contains("U+10FFFF", problems[1].Message);
        Assert.Equal(id, text.FontAssetId);
        Assert.Equal(1, text.FaceIndex);
    }

    [Fact]
    public void OnlyEffectiveSelectionsAreCheckedAndFallbackDoesNotReadUnreferencedProjectCopies()
    {
        var id = Guid.NewGuid();
        var text = new TextLayer("A字") { Runs = [new(0, 1, new() { FontAssetId = id }, ["Color"])] };
        Assert.Empty(TextPass.Inspect(text, _ => throw new InvalidOperationException()));
        var selection = TextStyles.Change(text, new() { FontAssetId = id }, ["FontAssetId", "FaceIndex"], 1, 2);
        var issue = Assert.Single(TextPass.Inspect(selection, key => key == id ? null : throw new InvalidOperationException()));
        Assert.Equal(id, issue.AssetId);
        Assert.Null(issue.Codepoint);
        Assert.Empty(TextPass.Inspect(TextStyles.Clear(selection, 1, 2)));
    }

    [Fact]
    public void UnstyledDrawingCommandsUseTheSameStrictMissingGlyphPolicyAsTextLayers()
    {
        using var fonts = new FontResolver(report: issue => throw new InvalidDataException(issue.Message));
        using var bitmap = new SKBitmap(128, 96);
        using var canvas = new SKCanvas(bitmap);
        var command = new DrawCommand(0, 0, 128, 44, 0xffffffff) { Shape = ShapeKind.Text, Content = "正文" };
        GeometryPass.Draw(canvas, [command], fonts: fonts);
        Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha != 0);
        var error = Assert.Throws<InvalidDataException>(() =>
            GeometryPass.Draw(canvas, [command with { Content = "\U0010FFFF" }], fonts: fonts));
        Assert.Contains("U+10FFFF", error.Message);
    }

    [Fact]
    public void ConcurrentFramesShareResolvedFacesAcrossSizesWithoutSharingParagraphState()
    {
        using var fonts = new FontResolver(report: issue => throw new InvalidDataException(issue.Message));
        byte[] Draw(int index)
        {
            using var bitmap = new SKBitmap(260, 112);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            var layer = new TextLayer($"标题 {index}") { FontSize = 30 + index * 10 };
            TextPass.Draw(canvas, SKRect.Create(bitmap.Width, bitmap.Height), layer, fonts: fonts);
            return bitmap.Bytes;
        }
        var results = new byte[12][];
        Parallel.For(0, results.Length, i => results[i] = Draw(i % 3));
        for (var i = 0; i < results.Length; i++)
        {
            Assert.Equal(Draw(i % 3), results[i]);
        }
    }

    [Fact]
    public void FrozenCollectionSelectsTheRequestedVariableFaceWithoutDependingOnTheExtension()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "snapshot.font");
            WriteCollection(path);
            Assert.True(FontResolver.IsValid(path, 0));
            Assert.True(FontResolver.IsValid(path, 1));
            Assert.False(FontResolver.IsValid(path, 2));
            var id = Guid.NewGuid();
            using var fonts = new FontResolver(_ => path, issue => throw new InvalidDataException(issue.Message));
            using var sans = fonts.Open(new(), id, 0, false);
            using var serif = fonts.Open(new(), id, 1, false);
            Assert.NotNull(sans);
            Assert.NotNull(serif);
            Assert.Equal("Noto Sans SC", sans.Font.Typeface.FamilyName);
            Assert.Equal("Noto Serif SC", serif.Font.Typeface.FamilyName);
            Assert.Equal(400, sans.Font.Typeface.FontWeight);
            Assert.Equal(400, serif.Font.Typeface.FontWeight);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    // Pack the two distributed sfnts in a TTC v1 container. Table offsets are absolute in a collection.
    private static void WriteCollection(string path)
    {
        using var output = File.Create(path);
        var files = DefaultFonts.Resources.Select(item => DefaultFonts.PathFor(item.Id)!).ToArray();
        var header = new byte[12 + 4 * files.Length];
        "ttcf"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 0x10000);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8), files.Length);
        output.Position = header.Length;
        for (var index = 0; index < files.Length; index++)
        {
            var data = File.ReadAllBytes(files[index]);
            var offset = checked((int)output.Position);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(12 + 4 * index), offset);
            var tables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
            for (var i = 0; i < tables; i++)
            {
                var location = data.AsSpan(12 + i * 16 + 8);
                BinaryPrimitives.WriteInt32BigEndian(location, offset + BinaryPrimitives.ReadInt32BigEndian(location));
            }
            output.Write(data);
            output.Position = (output.Position + 3) & ~3L;
        }
        output.Position = 0;
        output.Write(header);
    }
}
