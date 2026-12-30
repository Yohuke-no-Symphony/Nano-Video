using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class FontExportTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-font-export-");

    [Fact]
    public async Task ProjectFontsMatchPreviewAndIndependentFrameAfterRemovingOriginals()
    {
        var text = new TextLayer("标题 Ab\n字幕 Cd") { FontAssetId = DefaultFonts.SansId, FontSize = 38, Weight = 550 };
        text = TextStyles.SetFont(text, DefaultFonts.SerifId, [], 0, 2);
        var file = ProjectStore.Persist(Create(text));
        var frame = Path.Combine(root.FullName, "frame.png");
        var video = Path.Combine(root.FullName, "video.mp4");
        using var reference = new SKBitmap(320, 180, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var preview = await FramePipeline.LoadAsync(file, default))
        using (var canvas = new SKCanvas(reference))
        {
            var draw = await preview.EvaluateAsync(new(0, file.Document.FrameRate), default);
            draw(canvas);
        }
        Assert.Contains(reference.Pixels, pixel => pixel.Red > 160);
        using var frozen = await VersionExport.FreezeAsync(file, false);
        Assert.Equal(2, frozen.File.Document.Resources.Count(item => item.IsFont));
        foreach (var item in file.Document.Resources.Where(item => item.IsFont))
        {
            File.Delete(AssetDisk.Resolve(root.FullName, item.Path));
        }
        await Export(frozen, ExportTarget.Frame(frame, 0));
        using var actual = SKBitmap.Decode(frame);
        Assert.True(reference.Pixels.SequenceEqual(actual.Pixels));
        await Export(frozen, new(video));
        using var probe = await ExportTools.ProbeAsync(video);
        Assert.Equal("3", probe.RootElement.GetProperty("streams")[0].GetProperty("nb_frames").GetString());
    }

    [Fact]
    public async Task RevertingTheOnlyPinnedCharacterReleasesThePreviousStyleFontBeforeExport()
    {
        var old = new ProjectResource(Guid.NewGuid(), "Assets/Old.ttf");
        var styleId = Guid.NewGuid();
        var initial = new TextStyle { FontAssetId = old.Id, FontSize = 46 };
        var linked = TextStyles.Apply(new("AB"), initial, styleId);
        var recolored = TextStyles.Change(linked, initial with { Color = 0xFF80C0FF }, [nameof(TextStyle.Color)], 0, 1);
        var pinned = TextStyles.SetFont(linked, old.Id, [], 0, 1);
        var file = Create(recolored);
        var track = file.Document.Sequence.Tracks.Single();
        var second = track.Clips.Single() with { Id = Guid.NewGuid(), Text = pinned, Start = .1 };
        var style = new ProjectResource(styleId, "Assets/Title.nvstyle", JsonSerializer.Serialize(
            new TextStyleAsset(styleId, initial with { FontAssetId = DefaultFonts.SerifId })));
        var directory = Directory.CreateDirectory(Path.Combine(root.FullName, "Assets"));
        var path = Path.Combine(directory.FullName, old.Name);
        File.Copy(DefaultFonts.PathFor(DefaultFonts.SansId)!, path);
        track = track with { Clips = [track.Clips.Single(), second] };
        var stored = ProjectStore.Persist(file with { Document = file.Document with
        {
            Sequence = new() { Tracks = [track] }, Resources = [style, old]
        } });
        var resources = stored.Document.Resources;
        Assert.Equal(DefaultFonts.SerifId, TextStyles.At(TextStyles.Resolve(recolored, resources), 0).FontAssetId);
        Assert.Equal(old.Id, TextStyles.At(TextStyles.Resolve(pinned, resources), 0).FontAssetId);
        Assert.Equal(DefaultFonts.SerifId, TextStyles.At(TextStyles.Resolve(pinned, resources), 1).FontAssetId);
        File.Delete(path);
        await Assert.ThrowsAsync<InvalidDataException>(() => VersionExport.FreezeAsync(stored, false));
        var reverted = TextStyles.Revert(pinned, resources, [nameof(TextStyle.FontAssetId)], 0, 1);
        track = track with { Clips = [track.Clips[0], second with { Text = reverted }] };
        var repaired = stored with { Document = stored.Document with { Sequence = new() { Tracks = [track] } } };
        using var frozen = await VersionExport.FreezeAsync(repaired, false);
        Assert.DoesNotContain(frozen.File.Document.Resources, item => item.Id == old.Id);
        var frame = Path.Combine(root.FullName, "reverted.png");
        await Export(frozen, ExportTarget.Frame(frame, 3));
        Assert.True(File.Exists(frame));
    }

    [Theory]
    [InlineData("Invalid face", 77, "77")]
    [InlineData("Missing \U0010FFFF", 0, "U+10FFFF")]
    public async Task PreviewReportsFontProblemsAndWorkerPreservesExistingOutput(string content, int face, string detail)
    {
        var file = Create(new(content) { FontAssetId = DefaultFonts.SansId, FaceIndex = face });
        var issues = new List<FontIssue>();
        using (var preview = await FramePipeline.LoadAsync(file, default, fontIssue: issues.Add))
        using (var bitmap = new SKBitmap(320, 180))
        using (var canvas = new SKCanvas(bitmap))
        {
            var draw = await preview.EvaluateAsync(new(0, file.Document.FrameRate), default);
            draw(canvas);
        }
        Assert.Contains(issues, issue => issue.Message.Contains(detail) && issue.Message.Contains(content));
        var target = Path.Combine(root.FullName, "existing.mp4");
        await File.WriteAllTextAsync(target, "original");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VideoExport.RunAsync(file, target, default, overwrite: true));
        Assert.Contains(detail, error.Message);
        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    private static Task Export(VersionSnapshot frozen, ExportTarget target) =>
        VideoExport.RunFrozenAsync(frozen, target, default, null, false, false, null, null, null, null);

    private ProjectFile Create(TextLayer text)
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, .1) { Text = text, Box = new(310, 170) };
        var track = new Track(Guid.NewGuid(), "Text", TrackKind.Standard) { Clips = [title] };
        return new(Path.Combine(root.FullName, "show.nvproj"), new("Show", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] },
            Export = new(EncodeMode: HardwareMode.Cpu)
        });
    }

    public void Dispose() => root.Delete(true);
}
