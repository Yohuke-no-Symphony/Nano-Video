using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Media;
using NanoVideo.Media.Tests;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class StarterTemplateTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-templates-");

    [Fact]
    public async Task BuiltInTemplatesOpenAsSelfContainedTimelinesAndRenderWithoutCustomCode()
    {
        var library = new LibraryCatalog(root.FullName);
        var directory = Path.Combine(AppContext.BaseDirectory, "Templates", "Builtin");
        var files = Directory.GetFiles(directory, "*.nvproj");
        Assert.Equal(12, files.Length);
        var entries = library.ListTemplates().Where(item => item.BuiltIn).ToArray();
        Assert.Equal(files.Length, entries.Length);
        var music = entries.Where(entry => entry.TemplateCategory == "MusicVisualization").ToArray();
        Assert.Equal(8, music.Length);
        foreach (var entry in music)
        {
            var file = library.OpenTemplate(entry);
            var layer = Assert.Single(file.Document.Sequence.Tracks);
            var graph = Assert.Single(file.Document.Graphs);
            Assert.Equal(graph.Id, Assert.Single(layer.Clips).Generator?.GraphId);
            Assert.Empty(ScriptSources.Enumerate(file.Document));
            using var pipeline = await FramePipeline.LoadAsync(file, CancellationToken.None);
            var draw = await pipeline.EvaluateAsync(new(120, file.Document.FrameRate), CancellationToken.None);
            using var surface = SKSurface.Create(new SKImageInfo(192, 108));
            surface.Canvas.Scale(.1f);
            draw(surface.Canvas);
            var copy = library.CreateProject(entry, root.FullName, entry.Name);
            Assert.Single(ProjectStore.Open(copy.Path).Document.Sequence.Tracks);
        }
        Assert.NotEmpty(library.ListGroups());
    }

    [Theory]
    [InlineData("VideoCinema", 1920, 1080, 1)]
    [InlineData("VideoSnow", 1920, 1080, 1)]
    [InlineData("VideoWipe", 1920, 1080, 2)]
    [InlineData("VideoVertical", 1080, 1920, 3)]
    public async Task VideoTemplatesCreateIndependentSilentAnimatedTimelines(string key, int width, int height, int shots)
    {
        var library = new LibraryCatalog(root.FullName);
        var entry = VideoTemplate(library, key);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(entry.Path));
        Assert.Equal("VideoEffects", manifest.RootElement.GetProperty("TemplateCategory").GetString());
        var template = library.OpenTemplate(entry).Document;
        Assert.Empty(ScriptSources.Enumerate(template));
        Assert.Equal((width, height), (template.Width, template.Height));
        Assert.Equal(new FrameRate(30), template.FrameRate);
        var copy = library.CreateProject(entry, root.FullName, entry.Name);
        var original = ProjectStore.Open(copy.Path);
        var placeholder = Footage(original.Document);
        var added = library.OpenTimelineTemplate(entry).CreateTimeline(original);
        var reopened = ProjectStore.Open(added.Path);
        var document = reopened.Document;
        Assert.NotEqual(original.Document.TimelineId, document.TimelineId);
        var slots = "ABC".Take(shots).Select(letter => Footage(document, letter)).ToArray();
        Assert.NotEqual(placeholder.Id, slots[0].Id);
        Assert.All(slots, slot => Assert.True(slot.Duration > 0));
        Assert.Equal(placeholder.Id, Footage(TimelineFiles.Select(document, original.Document.TimelineId)).Id);
        Assert.Equal((width, height), (document.Width, document.Height));
        Assert.Empty(AssetCatalog.BindingIssues(document, true));
        using var pipeline = await FramePipeline.LoadAsync(reopened, default);
        Assert.Equal(10, pipeline.Duration);
        Assert.False(pipeline.Mix.HasAudio);
        using var first = await FrameAsync(pipeline, 60, document.FrameRate);
        using var later = await FrameAsync(pipeline, 220, document.FrameRate);
        var samples = Enumerable.Range(0, 60).SelectMany(y => Enumerable.Range(0, 60)
            .Select(x => first.GetPixel(x * width / 60, y * height / 60))).Where(c => c.Alpha > 128).Distinct().ToArray();
        Assert.True(samples.Length >= 3, $"{entry.Name} lacks visible layers.");
        Assert.True(Differences(first, later) > 30, $"{entry.Name} did not animate.");
        Save(entry.Name, first);
    }

    [Fact]
    public async Task CinemaTemplateRetainsScaleAnimationAndExportsTheReplacementVideo()
    {
        var library = new LibraryCatalog(root.FullName);
        var file = library.CreateProject(VideoTemplate(library, "VideoCinema"), root.FullName, "Cinema");
        var clip = Footage(file.Document);
        var scale = Assert.Single(clip.Curves, curve => curve.Property == "Scale");
        Assert.NotEqual(scale.Keys[0].NumericValue, scale.Keys[^1].NumericValue);
        var source = Path.Combine(root.FullName, "source.mp4");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:s=320x180:r=12:d=3,drawbox=color=blue:t=fill:enable='gte(t,2)'", "-c:v", "libx264", source);
        var metadata = await MediaProbe.ReadAsync(source);
        file = AssetCatalog.Import(file, source, out var asset, null, default);
        var sequence = ClipComponents.ReplaceContent(file.Document.Sequence, clip.Id,
            new MovieContent { AssetId = asset.Id, IncludeAudio = metadata.HasAudio },
            sourceDuration: metadata.DurationSeconds, graphs: file.Document.Graphs);
        ProjectStore.Save(file with { Document = file.Document with { Sequence = sequence } });
        var reopened = ProjectStore.Open(file.Path);
        var replaced = ClipComponents.GetClip(reopened.Document.Sequence, clip.Id);
        Assert.Equal(ClipKind.Video, replaced.Kind);
        Assert.Equal(asset.Id, replaced.AssetId);
        Assert.Equal(clip.Duration, replaced.Duration);
        Assert.Equal(scale.Keys, Assert.Single(replaced.Curves, curve => curve.Property == "Scale").Keys);
        var output = Path.Combine(root.FullName, "result.mp4");
        var settings = new VideoExportSettings(new(320, 180), new(24), new(1.75, 2.25))
        {
            EncodeMode = HardwareMode.Cpu, DecodeMode = HardwareMode.Cpu
        };
        await VideoExport.RunAsync(reopened, output, default, outputSettings: settings);
        using var probe = await ExportTools.ProbeAsync(output);
        var stream = Assert.Single(probe.RootElement.GetProperty("streams").EnumerateArray());
        Assert.Equal("video", stream.GetProperty("codec_type").GetString());
        using var movie = await VideoSource.OpenAsync(output, mode: HardwareMode.Cpu);
        var red = await movie.GetFrameAsync(.08);
        var blue = await movie.GetFrameAsync(.42);
        var changed = 0;
        for (var i = 0; i < red.Bgra.Length; i += 4)
        {
            if (red.Bgra[i + 2] > red.Bgra[i] + 96 && blue.Bgra[i] > blue.Bgra[i + 2] + 96)
            {
                changed++;
            }
        }
        Assert.True(changed > red.Width * red.Height / 100, $"Red-to-blue footage pixels: {changed}");
    }

    [Theory]
    [InlineData("VideoWipe", 2)]
    [InlineData("VideoVertical", 3)]
    public async Task TransitionTemplatesKeepCutsWhenAllShotsAreReplaced(string key, int count)
    {
        var library = new LibraryCatalog(root.FullName);
        var file = library.CreateProject(VideoTemplate(library, key), root.FullName, "Cuts");
        var sequence = file.Document.Sequence;
        var shots = Assert.Single(sequence.Tracks, track => track.Transitions.Length > 0);
        Assert.Equal(count - 1, shots.Transitions.Length);
        var colors = new[] { "red", "lime", "blue" };
        for (var i = 0; i < count; i++)
        {
            var source = Path.Combine(root.FullName, colors[i] + ".mp4");
            await ExportTools.RunAsync("ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i",
                $"color={colors[i]}:s=128x72:r=12:d=6", "-c:v", "libx264", source);
            file = AssetCatalog.Import(file, source, out var asset, null, default);
            sequence = ClipComponents.ReplaceContent(sequence, shots.Clips[i].Id,
                new MovieContent { AssetId = asset.Id, IncludeAudio = false }, sourceDuration: 6);
        }
        ProjectStore.Save(file with { Document = file.Document with { Sequence = sequence } });
        var reopened = ProjectStore.Open(file.Path);
        var result = reopened.Document.Sequence.Tracks.Single(track => track.Id == shots.Id);
        Assert.All(result.Clips, clip => Assert.Equal(ClipKind.Video, clip.Kind));
        Assert.Equal(shots.Transitions.Select(t => (t.LeftId, t.RightId, t.Duration, t.Effect.GraphId)),
            result.Transitions.Select(t => (t.LeftId, t.RightId, t.Duration, t.Effect.GraphId)));
        using var pipeline = await FramePipeline.LoadAsync(reopened, default);
        Assert.Equal(10, pipeline.Duration);
        for (var i = 0; i < count - 1; i++)
        {
            var time = result.Clips[i + 1].Start + result.Transitions[i].Duration / 2;
            var frame = (int)Math.Round(time * 30);
            using var before = await FrameAsync(pipeline, frame - 30, reopened.Document.FrameRate);
            using var during = await FrameAsync(pipeline, frame, reopened.Document.FrameRate);
            using var after = await FrameAsync(pipeline, frame + 30, reopened.Document.FrameRate);
            Assert.True(Differences(before, after) > 1000);
            Assert.True(Differences(before, during) > 1000);
            Assert.True(Differences(during, after) > 1000);
        }
    }

    private static LibraryEntry VideoTemplate(LibraryCatalog library, string key) =>
        Assert.Single(library.ListTemplates(), item => item.BuiltIn && item.TemplateCategory == "VideoEffects" &&
            Path.GetFileName(item.Path) == $"Builtin.{key}.nvproj");

    private static Clip Footage(ProjectDocument document, char letter = 'A') =>
        Assert.Single(document.Sequence.Tracks.SelectMany(track => track.Clips),
            clip => clip.Kind == ClipKind.Shape && clip.Name == LanguageCatalog.Get($"VideoFootage{letter}"));

    [Theory]
    [InlineData("极光雪岭", "Aurora")]
    [InlineData("霓虹落日", "Sunset")]
    [InlineData("星轨日蚀", "Orbit")]
    [InlineData("棱镜隧道", "Prism")]
    [InlineData("水墨远山", "Ink")]
    [InlineData("声波等高线", "Contour")]
    public async Task PersonalGeneratorTemplateRendersMotionAndRespondsToIndependentAudioSampling(string title, string mode)
    {
        using var audio = new AudioFixture();
        using var quiet = new AudioFixture(silent: true);
        AddBroadbandSignal(audio.Path);
        var library = new LibraryCatalog(audio.DirectoryPath);
        var input = NodeCatalog.Create("Audio", 0, 0);
        var energy = NodeCatalog.Create("Energy", 160, 0) with { Gain = 4 };
        var spectrum = NodeCatalog.Create("Spectrum", 160, 180);
        var backdrop = NodeCatalog.Create("Backdrop", 360, 0) with { Settings = new() { ["Mode"] = mode } };
        var output = Subgraphs.Port(false, "画面输出", "Layer", 600, 0);
        var graph = new GraphAsset(Guid.NewGuid(), title, new([input, spectrum, energy, backdrop, output],
        [
            new(input.Id, "audio", energy.Id, "audio"), new(input.Id, "audio", spectrum.Id, "audio"),
            new(energy.Id, "energy", backdrop.Id, "energy"), new(spectrum.Id, "series", backdrop.Id, "series"),
            new(backdrop.Id, "layer", output.Id, "value")
        ])) { Kind = GraphKind.Generator };
        var clip = new Clip(Guid.NewGuid(), title, ClipKind.Effect, 0, 2) { Generator = new(Guid.NewGuid(), graph.Id) };
        var visual = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("演示") with
        {
            Sequence = new() { Tracks = [visual] }, Graphs = [graph]
        };
        var entry = library.SaveTemplate(title, ProjectCreationService.Create(audio.DirectoryPath, document));
        var empty = library.CreateProject(entry, audio.DirectoryPath, "试听");
        Assert.Empty(empty.Document.Assets);
        var actual = Assert.Single(empty.Document.Graphs);
        Assert.Empty(ScriptSources.Enumerate(actual.Graph));
        Assert.Contains(mode, Backdrop.Modes.Keys);
        Assert.Equal(mode, Assert.Single(actual.Graph.Nodes, node => node.Kind == "Backdrop").Settings["Mode"]);
        Assert.Equal(actual.Id, empty.Document.Sequence.Tracks[0].Clips[0].Generator!.GraphId);
        ProjectFile Bound(string path)
        {
            var imported = AssetCatalog.Import(empty, path);
            var audioId = imported.Document.Assets.Single().Id;
            var current = imported.Document.Sequence.Tracks[0].Clips[0];
            var generator = current.Generator! with { Bindings = new() { [input.Id.ToString("N")] = audioId } };
            var track = visual with { Clips = [current with { Generator = generator }] };
            return imported with { Document = imported.Document with { Sequence = new() { Tracks = [track] } } };
        }
        var project = Bound(audio.Path);
        Assert.Empty(AssetCatalog.BindingIssues(project.Document, true));
        Assert.DoesNotContain(project.Document.Sequence.Tracks.SelectMany(track => track.Clips), clip => clip.HasSound);
        using var pipeline = await FramePipeline.LoadAsync(project, default);
        using var silent = await FramePipeline.LoadAsync(Bound(quiet.Path), default);
        Assert.False(pipeline.Mix.HasAudio);
        using var first = await Render(pipeline, 12);
        using var second = await Render(pipeline, 51);
        using var muted = await Render(silent, 12);
        using var again = await Render(pipeline, 12);
        Assert.True(Differences(first, second) > 100, "时间变化未反映画面运动。");
        Assert.True(Differences(first, muted) > 30, "同帧改变音频后画面变化不足。");
        Assert.Equal(0, Differences(first, again));
        Save(title, first);
    }

    [Theory]
    [InlineData("呼吸缩放")]
    [InlineData("声控微粒")]
    [InlineData("波形倒影")]
    public void ReusableGroupsCanBeInsertedTwiceWithIndependentParameters(string title)
    {
        var library = new LibraryCatalog(root.FullName);
        var item = Assert.Single(library.ListGroups(), entry => entry.BuiltIn && entry.Name == title);
        var first = library.InsertGroup(item, null, new([], [])).Graph!;
        var next = library.InsertGroup(item, null, first).Graph!;
        Assert.Empty(ScriptSources.Enumerate(next));
        Assert.Equal(2, next.Nodes.Select(n => n.GroupId).Distinct().Count());
        Assert.Equal(first.Nodes.Length * 2, GraphCompiler.Order(next).Length);
        Assert.Equal(first.Connections.Length * 2, next.Connections.Length);
        Assert.All(next.Nodes, node => Assert.Null(node.AssetId));
    }

    private static async Task<SKBitmap> FrameAsync(FramePipeline pipeline, int index, FrameRate rate)
    {
        var draw = await pipeline.EvaluateAsync(new(index, rate), default);
        var pixels = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(pixels);
        draw(canvas);
        canvas.Flush();
        return pixels;
    }

    private static async Task<SKBitmap> Render(FramePipeline pipeline, int index)
    {
        var pixels = await FrameAsync(pipeline, index, new(60));
        var colors = new HashSet<SKColor>();
        for (var y = 0; y < pixels.Height; y += 13)
        {
            for (var x = 0; x < pixels.Width; x += 13)
            {
                colors.Add(pixels.GetPixel(x, y));
            }
        }
        Assert.True(colors.Count > 100, "渲染结果缺乏可见层次。");
        Assert.Contains(colors, c => c.Alpha == 255 && Math.Max(c.Red, Math.Max(c.Green, c.Blue)) > 140);
        return pixels;
    }

    private static void AddBroadbandSignal(string path)
    {
        // A single tone lights only one or two bands. Vary the level of seeded broadband noise to cover the full spectrum.
        using var file = File.OpenWrite(path);
        using var writer = new BinaryWriter(file);
        file.Position = 44;
        var random = new Random(712);
        var low = 0d;
        var mid = 0d;
        while (file.Position < file.Length)
        {
            var noise = 2 * random.NextDouble() - 1;
            low += .012 * (noise - low);
            mid += .12 * (noise - mid);
            var gain = file.Position < file.Length / 4 ? .91 : .26;
            var value = (short)(short.MaxValue * Math.Clamp(gain * (2.2 * low + .69 * mid + .13 * noise), -1, 1));
            writer.Write(value);
            writer.Write(value);
        }
    }

    private static int Differences(SKBitmap left, SKBitmap right)
    {
        var count = 0;
        for (var y = 0; y < left.Height; y += 7)
        {
            for (var x = 0; x < left.Width; x += 7)
            {
                if (left.GetPixel(x, y) != right.GetPixel(x, y))
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static void Save(string title, SKBitmap pixels)
    {
        if (Environment.GetEnvironmentVariable("NANOVIDEO_STARTER_FRAMES") is not { Length: > 0 } path)
        {
            return;
        }
        Directory.CreateDirectory(path);
        using var image = SKImage.FromBitmap(pixels);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = new FileStream(Path.Combine(path, title + ".png"), FileMode.CreateNew);
        png.SaveTo(file);
    }

    public void Dispose() => root.Delete(true);
}
