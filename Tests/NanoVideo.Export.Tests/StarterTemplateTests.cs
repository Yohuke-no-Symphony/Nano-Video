using NanoVideo.Pipeline;
using SkiaSharp;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media.Tests;
using NanoVideo.Rendering;

namespace NanoVideo.Export.Tests;

public sealed class StarterTemplateTests
{
    [Fact]
    public async Task BuiltInTemplatesOpenAsSelfContainedTimelinesAndRenderWithoutCustomCode()
    {
        using var audio = new AudioFixture();
        var library = new LibraryCatalog(audio.DirectoryPath);
        var directory = Path.Combine(AppContext.BaseDirectory, "Templates", "Builtin");
        var files = Directory.GetFiles(directory, "*.nvproj");
        Assert.Equal(8, files.Length);
        var entries = library.ListTemplates().Where(item => item.BuiltIn).ToArray();
        Assert.Equal(files.Length, entries.Length);
        foreach (var entry in entries)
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
            var copy = library.CreateProject(entry, audio.DirectoryPath, entry.Name);
            Assert.Single(ProjectStore.Open(copy.Path).Document.Sequence.Tracks);
        }
        Assert.NotEmpty(library.ListGroups());
    }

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
        Assert.Null(project.Document.MasterId);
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
        using var input = new AudioFixture();
        var library = new LibraryCatalog(input.DirectoryPath);
        var item = Assert.Single(library.ListGroups(), entry => entry.BuiltIn && entry.Name == title);
        var first = library.InsertGroup(item, null, new([], [])).Graph!;
        var next = library.InsertGroup(item, null, first).Graph!;
        Assert.Empty(ScriptSources.Enumerate(next));
        Assert.Equal(2, next.Nodes.Select(n => n.GroupId).Distinct().Count());
        Assert.Equal(first.Nodes.Length * 2, GraphCompiler.Order(next).Length);
        Assert.Equal(first.Connections.Length * 2, next.Connections.Length);
        Assert.All(next.Nodes, node => Assert.Null(node.AssetId));
    }

    private static async Task<SKBitmap> Render(FramePipeline pipeline, int index)
    {
        var draw = await pipeline.EvaluateAsync(new(index, new(60)), default);
        var pixels = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(pixels);
        draw(canvas);
        canvas.Flush();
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
}
