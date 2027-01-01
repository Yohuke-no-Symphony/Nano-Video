using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class NightVoyageRenderTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-voyage-render-");

    [Fact]
    public void CoverIsBundledAndEveryBuiltInNodeGroupCanStillBeInserted()
    {
        using var stream = NightVoyage.OpenCover();
        using var image = SKBitmap.Decode(stream);
        Assert.Equal((960, 540), (image.Width, image.Height));
        Assert.True(image.GetPixel(680, 156).Red > 220);
        var library = new LibraryCatalog(root.FullName);
        Assert.Equal(8, library.ListTemplates().Count(item => item.TemplateCategory == "MusicVisualization"));
        var groups = library.ListGroups().Where(item => item.BuiltIn).ToArray();
        Assert.Equal(8, groups.Length);
        foreach (var group in groups)
        {
            var document = library.InsertGroup(group, null, new([], []));
            Assert.NotNull(document.Graph);
            Assert.NotEmpty(GraphCompiler.Order(document.Graph));
            Assert.Empty(ScriptSources.Enumerate(document));
        }
    }

    [Fact]
    public async Task EveryCoverAndAnimatedFrameRendersWithoutCodeOrExternalMedia()
    {
        var file = await NightVoyage.CreateAsync(root.FullName);
        Assert.Empty(ScriptSources.Enumerate(file.Document));
        var scenes = file.Document.Timelines.Where(t => t.Sequence.Tracks
            .SelectMany(track => track.Clips).Any(clip => clip.Kind == ClipKind.Audio)).ToArray();
        Assert.Equal(3, scenes.Length);
        foreach (var timeline in scenes)
        {
            var active = ProjectStore.Open(Path.Combine(file.DirectoryPath, timeline.Path));
            var audio = Assert.Single(active.Document.Sequence.Tracks.SelectMany(t => t.Clips), c => c.Kind == ClipKind.Audio);
            Assert.Equal(audio.AssetId, Assert.Single(active.Document.Sequence.Controllers).AssetId);
            using var pipeline = await FramePipeline.LoadAsync(active, default);
            Assert.True(pipeline.Mix.HasAudio);
            Assert.Equal(24, pipeline.Duration);
            using var first = await FrameAsync(active.Document, pipeline, 0);
            using var later = await FrameAsync(active.Document, pipeline, 270);
            SavePreview(first, timeline.Name);
            if (timeline.Id == file.Document.TimelineId)
            {
                using var cover = await FrameAsync(active.Document, pipeline, 0, .5f);
                SavePreview(cover, "封面");
            }
            var samples = Enumerable.Range(0, 80).SelectMany(y => Enumerable.Range(0, 100)
                .Select(x => new SKPointI(x * timeline.Width / 100, y * timeline.Height / 80))).ToArray();
            Assert.True(samples.Count(p => first.GetPixel(p.X, p.Y) != later.GetPixel(p.X, p.Y)) > samples.Length / 4);
            Assert.True(samples.Count(p => first.GetPixel(p.X, p.Y).Red > 215) > 120);
            Assert.True(samples.Count(p => first.GetPixel(p.X, p.Y).Blue is > 25 and < 125) > 1200);
        }
    }

    [Fact]
    public async Task ChangingTheOrdinaryGraphParameterDimsTheStarsInTheActualFrame()
    {
        var file = await NightVoyage.CreateAsync(root.FullName);
        var document = file.Document;
        var graph = Assert.Single(document.Graphs);
        var intensity = graph.Graph.Nodes.Single(n => n.Kind == "GraphInput" && n.Ports[0].Type == "Number");
        using var original = await FramePipeline.LoadAsync(file, default);
        using var before = await FrameAsync(document, original, 30);
        var effect = Assert.Single(ProjectReferences.Effects(document.Sequence));
        effect.Parameters[intensity.Id.ToString("N")] = 0;
        using var dimmed = await FramePipeline.LoadAsync(file, default);
        using var after = await FrameAsync(document, dimmed, 30);
        var differences = 0;
        for (var y = 0; y < before.Height; y += 3)
        {
            for (var x = 0; x < before.Width; x += 3)
            {
                if (before.GetPixel(x, y).Red - after.GetPixel(x, y).Red > 12)
                {
                    differences++;
                }
            }
        }
        Assert.True(differences > 150, $"Changed star samples: {differences}");
    }

    [Theory]
    [InlineData("夜航", false, 1360, 307)]
    [InlineData("夜航 · 竖屏", false, 628, 820)]
    [InlineData("雨停以前", false, 1360, 372)]
    [InlineData("夜航", true, 1360, 307)]
    public async Task RealWorkerEncodesTheChosenArtworkAndSignal(string name, bool code, int x, int y)
    {
        var file = await NightVoyage.CreateAsync(root.FullName, includeCode: code);
        var timeline = file.Document.Timelines.Single(t => t.Name == name);
        var selected = ProjectStore.Open(Path.Combine(file.DirectoryPath, timeline.Path));
        var offline = selected with
        {
            Document = selected.Document with { Range = new(0, .2), Export = new(EncodeMode: HardwareMode.Cpu) }
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var output = Path.Combine(root.FullName, name + ".mp4");
        await VideoExport.RunAsync(offline, output, timeout.Token, trusted: code);
        using var probe = await ExportTools.ProbeAsync(output);
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        Assert.Contains(streams, s => s.GetProperty("codec_type").GetString() == "audio");
        var video = Assert.Single(streams, s => s.GetProperty("codec_type").GetString() == "video");
        Assert.Equal(timeline.Width, video.GetProperty("width").GetInt32());
        Assert.Equal(timeline.Height, video.GetProperty("height").GetInt32());
        Assert.Equal("6", video.GetProperty("nb_frames").GetString());
        using var movie = await VideoSource.OpenAsync(output, mode: HardwareMode.Cpu);
        var frame = await movie.GetFrameAsync(.08);
        Assert.True(frame.Bgra[(y * timeline.Width + x) * 4 + 2] > 205);
        Assert.Empty(Directory.GetDirectories(Path.Combine(file.DirectoryPath, "versions", "queue")));
        if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_PUBLISHED_DESKTOP") is { Length: > 0 } desktop)
        {
            await PublishedExample.VerifyAsync(root, desktop, selected, code, timeline.Variant is not null);
        }
    }

    [Fact]
    public async Task ProgrammableEditionRendersWithPermissionAndPreviewsTwelveChapterTitles()
    {
        var project = await NightVoyage.CreateAsync(root.FullName, includeCode: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => VersionExport.FreezeAsync(project, false));
        var compiled = ProjectScripts.Compile(project.Document.Scripts);
        Assert.True(compiled.Success, compiled.Message);
        Assert.Single(compiled.Components);
        var tool = Assert.Single(compiled.EditorTools).Key;
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(compiled);
        var snapshot = EditorSnapshot.From(project.Document, 27);
        var proposal = await worker.PlanAsync(tool, snapshot, new(), TimeSpan.FromSeconds(15), true);
        Assert.True(proposal.Success, string.Join(Environment.NewLine, proposal.Diagnostics.Select(d => d.Message)));
        var changes = Assert.IsType<EditorChangeSet>(proposal.Changes);
        Assert.Equal(12, changes.AddClips.Length);
        Assert.All(changes.AddClips, item => Assert.Equal(2, item.Clip.Curves.Length));
        var plan = EditorToolPlan.Preview(project.Document, snapshot.Revision, changes);
        Assert.Equal(project.Document.Sequence.Tracks.Length + 1, plan.After.Sequence.Tracks.Length);
        var preview = project with { Document = plan.Apply(project.Document, 27) };
        using var pipeline = await FramePipeline.LoadAsync(preview, default, trusted: true);
        using var frame = await FrameAsync(preview.Document, pipeline, 32);
        SavePreview(frame, "夜航 · 可编程");
        Assert.NotEqual(SKColors.Black, frame.GetPixel(1360, 307));
        var chapterPixels = Enumerable.Range(932, 47).Sum(y =>
            Enumerable.Range(225, 320).Count(x => frame.GetPixel(x, y) is { Red: > 220, Green: > 197, Blue: > 160 }));
        Assert.True(chapterPixels > 200, $"Chapter title visible pixels: {chapterPixels}");
        Assert.Equal(project.Document.Sequence.Tracks.Length, ProjectStore.Open(project.Path).Document.Sequence.Tracks.Length);
    }

    private static async Task<SKBitmap> FrameAsync(ProjectDocument document, FramePipeline pipeline, long frame, float scale = 1)
    {
        var draw = await pipeline.EvaluateAsync(new(frame, document.FrameRate), default);
        var pixels = new SKBitmap((int)(document.Width * scale), (int)(document.Height * scale));
        using var canvas = new SKCanvas(pixels);
        canvas.Scale(scale);
        draw(canvas);
        return pixels;
    }

    private static void SavePreview(SKBitmap frame, string title)
    {
        if (Environment.GetEnvironmentVariable("NANOVIDEO_VOYAGE_PREVIEWS") is not { Length: > 0 } directory)
        {
            return;
        }
        Directory.CreateDirectory(directory);
        using var png = frame.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(Path.Combine(directory, title + ".png"));
        png.SaveTo(stream);
    }

    public void Dispose() => root.Delete(true);
}
