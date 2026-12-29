using NanoVideo.Pipeline;
using SkiaSharp;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;

namespace NanoVideo.Export.Tests;

public sealed class StudioRecipeTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("NanoVideo-recipe-");

    [Fact]
    public async Task CombinesEffectAssetsAndReusesAPersonalGroupInAnEmptyProject()
    {
        var delivery = Environment.GetEnvironmentVariable("NANOVIDEO_RECIPE_DIR");
        var keep = !string.IsNullOrWhiteSpace(delivery);
        var library = new LibraryCatalog(root.FullName);
        var file = ProjectCreationService.Create(root.FullName, new("工作稿", 480, 270, new(24)));
        var master = await SignalAsync("粉红噪声", "anoisesrc=color=pink:seed=7:amplitude=0.08");
        file = AssetCatalog.Import(file, master, link: false);
        var masterId = file.Document.Assets.Single().Id;
        file = file with { Document = file.Document with { MasterId = masterId } };
        var mirror = Assert.Single(library.ListGroups(), item => item.BuiltIn && item.Name == "镜像频谱");
        var imageNode = NodeCatalog.Create("Image", 0, 0);
        var layer = NodeCatalog.Create("Blend", 750, 0);
        var output = Subgraphs.Port(false, "画面输出", "Layer", 1040, 0);
        var graph = library.InsertGroup(mirror, file, new([imageNode, layer, output], []), 28, 530).Graph!;
        var reflection = graph.Nodes.Single(n => n.Kind == "MirrorSpectrum");
        graph = graph with
        {
            Connections = [.. graph.Connections, new(imageNode.Id, "layer", layer.Id, "bottom"),
                new(reflection.Id, "layer", layer.Id, "top"), new(layer.Id, "layer", output.Id, "value")]
        };
        var track = await SignalAsync("分析脉冲", "sine=frequency=937.5");
        var midi = Path.Combine(root.FullName, "单次触发.mid");
        File.WriteAllBytes(midi,
        [
            .. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96,
            .. "MTrk"u8, 0, 0, 0, 13, 48, 0x90, 60, 96, 0x82, 0x20, 0x80, 60, 0, 0, 0xff, 0x2f, 0
        ]);
        var image = Path.Combine(root.FullName, "潮汐.png");
        DrawBackdrop(image);
        foreach (var path in new[] { track, midi, image })
        {
            file = AssetCatalog.Import(file, path);
        }
        var imageId = file.Document.Assets.Single(a => a.Kind == AssetKind.Image).Id;
        graph = Customize(graph, file.Document, reflection.GroupId);
        file = AssetCatalog.Collect(Arrange(file, graph, masterId));
        var organized = AssetFolders.Create(file.Document, AssetFolders.Root, "舞台");
        var stageFolder = organized.Folders[^1].Id;
        organized = AssetFolders.Create(organized, stageFolder, "光效");
        var lightFolder = organized.Folders[^1].Id;
        foreach (var node in AssetFolders.Scripts(organized))
        {
            organized = AssetFolders.MoveScript(organized, node.Id, node.Kind == "Shader" ? lightFolder : stageFolder);
        }
        organized = AssetFolders.Create(organized, AssetFolders.Root, "分析素材");
        foreach (var source in organized.Assets.Where(item => item.Id != organized.MasterId && item.Kind == AssetKind.Audio))
        {
            organized = AssetFolders.MoveAsset(organized, source.Id, organized.Folders[^1].Id);
        }
        file = file with { Document = organized };
        file = ProjectStore.Persist(file);
        var group = library.SaveGroup("星潮组合", file, graph, graph.Nodes.Select(n => n.Id).ToHashSet());
        var personal = library.OpenTemplate(library.SaveTemplate("星潮模板", file));
        var target = ProjectCreationService.Create(root.FullName, keep ? ProjectDocument.CreateDefault("星潮")
            : new("星潮", 480, 270, new(24)));
        var copy = library.InsertGroup(group, target, new([], []));
        var copiedImage = copy.Assets.Single(a => a.Kind == AssetKind.Image);
        Assert.NotEqual(imageId, copiedImage.Id);
        Assert.Equal("星潮", Assert.Single(personal.Document.Sequence.Markers).Name);
        var audio = personal.Document.Assets.Single(a => a.Id == personal.Document.MasterId);
        target = AssetCatalog.Import(target with { Document = copy }, AssetCatalog.Resolve(personal, audio), link: false);
        target = Arrange(target, copy.Graph!, target.Document.Assets.Last().Id);
        ProjectStore.Save(target);
        await VerifyAsync(ProjectStore.Open(target.Path), keep ? delivery : null);
    }

    private static ProjectFile Arrange(ProjectFile file, NodeGraph graph, Guid master)
    {
        var asset = new GraphAsset(Guid.NewGuid(), "星潮", graph) { Kind = GraphKind.Generator };
        var effect = new EffectInstance(Guid.NewGuid(), asset.Id);
        var visual = new Track(Guid.NewGuid(), "演出", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "星潮", ClipKind.Effect, 0, 3) { Generator = effect }]
        };
        var audio = new Track(Guid.NewGuid(), "主音轨", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "音源", ClipKind.Audio, 0, 3) { AssetId = master }]
        };
        var sequence = new TimelineSequence
        {
            Tracks = [visual, audio],
            Markers = [new(Guid.NewGuid(), "星潮", 0, MarkerKind.Chapter)]
        };
        return file with
        {
            Document = ScriptAssets.Normalize(file.Document with
            {
                Graph = null, Graphs = [asset], Sequence = sequence, MasterId = master
            })
        };
    }

    private static NodeGraph Customize(NodeGraph graph, ProjectDocument project, Guid? mirrorGroup)
    {
        var analysis = project.Assets.Single(a => a.Kind == AssetKind.Audio && a.Id != project.MasterId);
        var input = graph.Nodes.Single(n => n.Kind == "Audio" && n.GroupId == mirrorGroup);
        var image = graph.Nodes.Single(n => n.Kind == "Image");
        var spectrum = graph.Nodes.Single(n => n.Kind == "DualSpectrum");
        var output = graph.Nodes.Single(n => n.Kind == "GraphOutput");
        var prior = graph.Connections.Single(e => e.To == output.Id);
        var backdrop = graph.Connections.Single(e => e.From == image.Id);
        var stage = NodeCatalog.Create("Stage", 650, 350) with { Color = 0xFF85DAFF };
        var lighting = NodeCatalog.Create("Blend", 650, -78);
        var energy = NodeCatalog.Create("Energy", 236, 780);
        var code = NodeCatalog.Create("Code", 444, 780) with
        {
            Label = "脉冲增益", Source = "return Math.Clamp(0.15 + 5 * energy, 0.15, 1.0);"
        };
        var bars = NodeCatalog.Create("Bars", 850, 640) with { Gain = .24, Color = 0xAA84F4EA };
        var mix = NodeCatalog.Create("Blend", 1280, 420);
        var shader = NodeCatalog.Create("Shader", 1490, 440) with
        {
            Label = "扫光",
            Source = """
                Texture2D<float4> inputLayer;
                float2 resolution;
                float time, energy;
                float4 PSMain(float4 position : SV_Position) : SV_Target {
                    float2 p = position.xy;
                    float2 uv = p / resolution;
                    float sweep = uv.x + 0.16 * uv.y - 1.3 * frac(time / 3.0);
                    float k = exp(-90.0 * sweep * sweep) * energy;
                    return inputLayer.Load(int3(p, 0)) + k * float4(0.18, 0.33, 0.36, 0.0);
                }
                """
        };
        var nodes = graph.Nodes.Select(n => n.Kind switch
        {
            "Audio" when n.Id == input.Id => n with { AssetId = analysis.Id },
            "Midi" => n with { AssetId = project.Assets.Single(a => a.Kind == AssetKind.Midi).Id },
            "Image" => n with { AssetId = project.Assets.Single(a => a.Kind == AssetKind.Image).Id },
            "Ring" => n with { Gain = 240, Settings = new(n.Settings) { ["AnchorY"] = "0.33" } },
            "MirrorSpectrum" => n with { Settings = new(n.Settings) { ["AnchorY"] = "0.433" } },
            "Output" => n with { X = 1700, Y = 440 },
            _ => n
        });
        return new([.. nodes, stage, lighting, energy, code, bars, mix, shader],
        [
            .. graph.Connections.Except([prior, backdrop]),
            new(spectrum.Id, "series", stage.Id, "series"), new(image.Id, "layer", lighting.Id, "bottom"),
            new(stage.Id, "layer", lighting.Id, "top"), backdrop with { From = lighting.Id },
            new(input.Id, "audio", energy.Id, "audio"), new(energy.Id, "energy", code.Id, "energy"),
            new(code.Id, "value", bars.Id, "energy"), new(spectrum.Id, "series", bars.Id, "series"),
            prior with { To = mix.Id, Input = "bottom" }, new(bars.Id, "layer", mix.Id, "top"),
            new(mix.Id, "layer", shader.Id, "input"), new(code.Id, "value", shader.Id, "energy"),
            prior with { From = shader.Id }
        ]);
    }

    private static async Task VerifyAsync(ProjectFile file, string? delivery)
    {
        Assert.Equal(4, file.Document.Assets.Length);
        var folders = file.Document.Folders.ToDictionary(folder => folder.Id);
        var shader = Assert.Single(AssetFolders.Scripts(file.Document), node => node.Kind == "Shader");
        var effects = folders[AssetFolders.FolderOf(file.Document, shader)];
        Assert.Equal("光效", effects.Name);
        Assert.Equal("舞台", folders[effects.ParentId!.Value].Name);
        Assert.Single(file.Document.AssetFolderIds);
        Assert.All(file.Document.Assets, a => Assert.False(a.Linked));
        Assert.False(new ScriptTrust().Allows(file.Document));
        using var pipeline = await FramePipeline.LoadAsync(file, default, trusted: true);
        var midi = Assert.Single(file.Document.Assets, asset => asset.Kind == AssetKind.Midi);
        Assert.Single(pipeline.Performance(midi.Id)!.Score.Notes);
        var rate = file.Document.FrameRate;
        using var preview = await PreviewAsync(pipeline, rate);
        var movie = Path.Combine(file.DirectoryPath, "星潮.mp4");
        await VideoExport.RunAsync(file, movie, default, trusted: true);
        using var probe = await ExportTools.ProbeAsync(movie);
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = Assert.Single(streams, stream => stream.GetProperty("codec_type").GetString() == "video");
        Assert.Equal($"{3 * rate.Numerator}", video.GetProperty("nb_frames").GetString());
        var audio = Assert.Single(streams, stream => stream.GetProperty("codec_type").GetString() == "audio");
        Assert.Equal(2, audio.GetProperty("channels").GetInt32());
        Assert.Single(probe.RootElement.GetProperty("chapters").EnumerateArray());
        if (delivery is not null)
        {
            var copy = ProjectCreationService.Create(delivery, file.Document, file);
            File.Copy(movie, Path.Combine(copy.DirectoryPath, "星潮.mp4"));
            using var data = preview.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(copy.DirectoryPath, "预览.png"), data.ToArray());
        }
    }

    private static async Task<SKBitmap> PreviewAsync(FramePipeline pipeline, FrameRate rate)
    {
        var draw = await pipeline.EvaluateAsync(new(rate.Numerator, rate), default);
        var frame = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(frame);
        draw(canvas);
        return frame;
    }

    private async Task<string> SignalAsync(string name, string generator)
    {
        var path = Path.Combine(root.FullName, name + ".wav");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            $"{generator}:sample_rate=48000:duration=3,tremolo=f=1.5:d=0.85,afade=t=in:d=0.1,afade=t=out:st=2.6:d=0.4",
            "-ac", "2", path);
        return path;
    }

    private static void DrawBackdrop(string path)
    {
        using var bitmap = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bitmap);
        using var gradient = SKShader.CreateRadialGradient(new(960, 356), 1080,
            [new SKColor(0xFF246178), new SKColor(0xFF182C50), new SKColor(0xFF060D21)], [0, .48f, 1], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = gradient, IsAntialias = true };
        canvas.DrawPaint(paint);
        paint.Shader = null;
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = new(140, 224, 255, 42);
        for (var i = 0; i < 36; i++)
        {
            using var wave = new SKPath();
            wave.MoveTo(0, 450 + 8 * i);
            wave.CubicTo(620, 10 + 22 * i, 1280, 910 - 18 * i, 1920, 360 + 8 * i);
            canvas.DrawPath(wave, paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    public void Dispose() => root.Delete(true);
}
