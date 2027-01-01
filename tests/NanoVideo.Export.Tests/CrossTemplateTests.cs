using NanoVideo.Pipeline;
using SkiaSharp;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Media.Tests;

namespace NanoVideo.Export.Tests;

public sealed class CrossTemplateTests
{
    private const int SAMPLE_FRAME = 3;

    [Fact]
    public async Task CollectedRingAndLanesRenderAfterMovingWithoutSourcesOrCache()
    {
        using var fixture = new AudioFixture(.5);
        var events = Path.Combine(fixture.DirectoryPath, "单次触发.nvasset");
        await File.WriteAllTextAsync(events, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":0.5,"TrackNames":["校准"],"Notes":[{"Start":0,"End":0.375,"Track":0,"Pitch":60,"Velocity":0.787401575}],"BarCount":1}}""");
        var file = ProjectCreationService.Create(fixture.DirectoryPath, new("混合", 480, 270, new(24)));
        file = AssetCatalog.Import(AssetCatalog.Import(file, fixture.Path), events);
        var library = new LibraryCatalog(fixture.DirectoryPath);
        var groups = library.ListGroups();
        var ringGroup = Assert.Single(groups, entry => entry.BuiltIn && entry.Name == "环形频谱");
        var laneGroup = Assert.Single(groups, entry => entry.BuiltIn && entry.Name == "弧形光轨");

        var output = Subgraphs.Port(false, "画面输出", "Layer", 960, 100);
        var graph = library.InsertGroup(ringGroup, file, new([output], []), 0, 0).Graph!;
        var ring = Assert.Single(graph.Nodes, n => n.Kind == "Ring");
        var direct = new Connection(ring.Id, "layer", output.Id, "value");
        graph = graph with
        {
            Nodes = graph.Nodes.Select(n => n.Id == ring.Id
                ? n with { Gain = 8, Settings = new(n.Settings) { ["AnchorX"] = "0.25" } }
                : n).ToArray(),
            Connections = [.. graph.Connections, direct]
        };
        var ringOnly = await RenderAsync(WithGraph(file, graph));
        graph = library.InsertGroup(laneGroup, file, graph, 0, 480).Graph!;
        var lanes = Assert.Single(graph.Nodes, n => n.Kind == "Lanes");
        var internalEdges = graph.Connections.Where(edge => edge != direct).ToArray();
        var lanesOnly = await RenderAsync(WithGraph(file, graph with
        {
            Connections = [.. internalEdges, direct with { From = lanes.Id }]
        }));
        var blend = NodeCatalog.Create("Blend", 740, 180);
        graph = new([.. graph.Nodes, blend],
        [
            .. internalEdges,
            new(lanes.Id, "layer", blend.Id, "bottom"),
            new(ring.Id, "layer", blend.Id, "top"),
            direct with { From = blend.Id }
        ]);
        file = WithGraph(file, graph);
        var mixed = await RenderAsync(file);
        Assert.NotEqual(ringOnly, mixed);
        Assert.NotEqual(lanesOnly, mixed);

        var reopened = await MoveAndReopenAsync(file, fixture, events);
        Assert.Equal(graph.Connections, reopened.Document.Graphs.Single().Graph.Connections);
        var restored = Assert.Single(reopened.Document.Graphs.Single().Graph.Nodes, n => n.Id == ring.Id);
        Assert.Equal(8, restored.Gain);
        Assert.Equal("0.25", restored.Settings["AnchorX"]);
        Assert.Equal(mixed, await RenderAsync(reopened));

        var entry = library.SaveTemplate("混合特效", reopened);
        var target = ProjectCreationService.Create(fixture.DirectoryPath, ProjectDocument.CreateDefault("新工程"));
        var imported = library.OpenTimelineTemplate(entry).CreateTimeline(target);
        library.Delete(entry);
        Directory.Delete(reopened.DirectoryPath, true);
        var independent = ProjectStore.Open(imported.Path);
        Assert.Equal(mixed, await RenderAsync(independent));
        await VerifyMovieAsync(independent, mixed, ringOnly, lanesOnly);
    }

    private static async Task<ProjectFile> MoveAndReopenAsync(ProjectFile file, AudioFixture fixture, string events)
    {
        ProjectStore.Save(file);
        File.Delete(fixture.Path);
        File.Delete(events);
        var moved = Path.Combine(fixture.DirectoryPath, "迁移后");
        Directory.Move(file.DirectoryPath, moved);
        var cache = Path.Combine(moved, "Caches");
        Assert.NotEmpty(Directory.EnumerateFiles(cache, "*", SearchOption.AllDirectories));
        Directory.Delete(cache, true);
        var reopened = ProjectStore.Open(Path.Combine(moved, Path.GetFileName(file.Path)));
        var saved = await File.ReadAllTextAsync(reopened.Path);
        Assert.DoesNotContain(Path.GetFileName(fixture.DirectoryPath), saved);
        Assert.DoesNotContain("References", saved, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(file.Document.Assets.Select(a => a.Id), reopened.Document.Assets.Select(a => a.Id));
        Assert.All(reopened.Document.Assets, asset =>
        {
            Assert.StartsWith("Assets/", asset.Path);
            Assert.False(Path.IsPathRooted(asset.Path));
            Assert.True(File.Exists(AssetCatalog.Resolve(reopened, asset)));
        });
        return reopened;
    }

    private static async Task VerifyMovieAsync(ProjectFile file, byte[] mixed, byte[] ringOnly, byte[] lanesOnly)
    {
        var destination = Path.Combine(file.DirectoryPath, "混合.mp4");
        await VideoExport.RunAsync(file, destination, default);
        using var probe = await ExportTools.ProbeAsync(destination);
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var audio = Assert.Single(streams, s => s.GetProperty("codec_type").GetString() == "audio");
        Assert.Equal(2, audio.GetProperty("channels").GetInt32());
        var video = Assert.Single(streams, s => s.GetProperty("codec_type").GetString() == "video");
        Assert.Equal(file.Document.Width, video.GetProperty("width").GetInt32());
        Assert.Equal(file.Document.Height, video.GetProperty("height").GetInt32());
        Assert.Equal("12", video.GetProperty("nb_frames").GetString());
        Assert.Equal("24/1", video.GetProperty("avg_frame_rate").GetString());

        // After lossy encoding, the frame should be closer to the blended preview than to either individual layer.
        var decoded = Path.Combine(file.DirectoryPath, "对照.bgra");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-xerror", "-i", destination,
            "-vf", $"select=eq(n\\,{SAMPLE_FRAME})", "-frames:v", "1", "-pix_fmt", "bgra", "-f", "rawvideo", decoded);
        var pixels = await File.ReadAllBytesAsync(decoded);
        Assert.Equal(mixed.Length, pixels.Length);
        long Error(byte[] frame) => pixels.Zip(frame, (a, b) => (long)(a - b) * (a - b)).Sum();
        Assert.True(Error(mixed) < Math.Min(Error(ringOnly), Error(lanesOnly)));
    }

    private static ProjectFile WithGraph(ProjectFile file, NodeGraph graph)
    {
        var audioId = file.Document.Assets.Single(a => a.Kind == AssetKind.Audio).Id;
        var midiId = file.Document.Assets.Single(a => a.Kind == AssetKind.Midi).Id;
        var audio = new Track(Guid.NewGuid(), "音频", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "音频", ClipKind.Audio, 0, .5) { AssetId = audioId }]
        };
        var midi = new Track(Guid.NewGuid(), "事件", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "事件", ClipKind.Midi, 0, .5) { AssetId = midiId }]
        };
        var asset = new GraphAsset(Guid.NewGuid(), "混合", graph) { Kind = GraphKind.Generator };
        var generator = new EffectInstance(Guid.NewGuid(), asset.Id)
        {
            Bindings = graph.Nodes.Where(n => n.Kind is "Audio" or "Midi")
                .ToDictionary(n => n.Id.ToString("N"), n => n.Kind == "Audio" ? audio.Id : midi.Id)
        };
        var visual = new Track(Guid.NewGuid(), "视觉", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "混合", ClipKind.Effect, 0, .5) { Generator = generator }]
        };
        return file with
        {
            Document = file.Document with
            {
                Graphs = [asset], Sequence = new() { Tracks = [visual, midi, audio] }
            }
        };
    }

    private static async Task<byte[]> RenderAsync(ProjectFile file)
    {
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        var draw = await pipeline.EvaluateAsync(new(SAMPLE_FRAME, file.Document.FrameRate), default);
        using var bitmap = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.Bytes;
    }
}
