using NanoVideo.Pipeline;
using System.Globalization;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class TimelineRangeTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-cut-");

    [Theory]
    [InlineData(false, 35, 1050)]
    [InlineData(true, 5, 150)]
    public void IndependentClocksSelectAnimationOrigin(bool restart, double time, long index)
    {
        var range = new VideoRange(30, 45, restart);
        var frame = range.Map(new(150, new(30)), 100);
        Assert.Equal(time, frame.TimeSeconds.TotalSeconds);
        Assert.Equal(index, frame.FrameIndex);
        Assert.Equal(5, frame.TimelineSeconds);
        Assert.Equal(35, frame.SourceSeconds);
        Assert.Equal(1d / 3, frame.TimelineProgress);
        Assert.Equal(.35, frame.SourceProgress);
        Assert.Throws<InvalidDataException>(() => new VideoRange(2, 1).Duration(10));
        Assert.Throws<InvalidDataException>(() => range.Duration(44));
    }

    [Fact]
    public async Task SelectedIntervalUsesSourceAudioAndRebasesChapters()
    {
        var wav = Path.Combine(root.FullName, "校时.wav");
        var output = Path.Combine(root.FullName, "选段.mp4");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "aevalsrc=if(lt(t\\,1)\\,0\\,0.35*sin(2*PI*600*t)):d=2:s=48000", wav);
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("范围", 320, 180, new(24))
        {
            Range = new(1, 1.5), Sequence = new()
            {
                Markers =
                [
                    new(Guid.NewGuid(), "尾声", 1.75, MarkerKind.Chapter),
                    new(Guid.NewGuid(), "中段", 1.25, MarkerKind.Chapter),
                    new(Guid.NewGuid(), "起奏点", 1.1, MarkerKind.Point),
                    new(Guid.NewGuid(), "首章", 0, MarkerKind.Chapter)
                ]
            }
        });
        file = ExportTools.AddAudioClip(file, wav, 2);
        var snapshot = ProjectStore.Open(file.Path);
        using var cut = await FramePipeline.LoadAsync(snapshot, default);
        using var full = await FramePipeline.LoadAsync(snapshot with
        {
            Document = snapshot.Document with { Range = new() }
        }, default);
        Assert.Equal(.5, cut.Duration, 4);
        using var first = await Render(cut, 0);
        using var reference = await Render(full, 24);
        Assert.True(first.Bytes.AsSpan().SequenceEqual(reference.Bytes));
        await VideoExport.RunAsync(snapshot, output, default);
        using var probe = await ExportTools.ProbeAsync(output);
        var chapters = probe.RootElement.GetProperty("chapters").EnumerateArray().ToArray();
        Assert.Equal(2, chapters.Length);
        Assert.Equal("首章", chapters[0].GetProperty("tags").GetProperty("title").GetString());
        Assert.Equal("中段", chapters[1].GetProperty("tags").GetProperty("title").GetString());
        Assert.Equal(.25, double.Parse(chapters[1].GetProperty("start_time").GetString()!, CultureInfo.InvariantCulture), 3);
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        Assert.Equal("12", streams.Single(s => s.GetProperty("codec_type").GetString() == "video").GetProperty("nb_frames").GetString());
        var pcm = Path.Combine(root.FullName, "audio.raw");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output, "-map", "0:a:0", "-ac", "1",
            "-ar", "48000", "-f", "s16le", pcm);
        var samples = File.ReadAllBytes(pcm);
        Assert.InRange(samples.Length / 2, 23999, 25024);
        Assert.True(Enumerable.Range(0, 4800).Max(i => (int)BitConverter.ToInt16(samples, 2 * i)) > 5000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NotesAcrossTheInPointKeepTheirMidiBeatAndOffset(bool restart)
    {
        var wave = Path.Combine(root.FullName, "source.wav");
        var midi = Path.Combine(root.FullName, "hold.mid");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:d=3", wave);
        File.WriteAllBytes(midi,
        [
            .. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96,
            .. "MTrk"u8, 0, 0, 0, 13, 0, 0x90, 64, 96, 0x83, 0, 0x80, 64, 0, 0, 0xff, 0x2f, 0
        ]);
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("跨选段长音") with
        {
            Range = new(1, 2, restart)
        });
        file = ExportTools.AddAudioClip(file, wave, 3);
        file = AssetCatalog.Import(file, midi);
        var score = file.Document.Assets.Single(a => a.Kind == AssetKind.Midi);
        var midiTrack = new Track(Guid.NewGuid(), "长音", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "延迟", ClipKind.Midi, .125, 2) { AssetId = score.Id }]
        };
        var sequence = new TimelineSequence { Tracks = [.. file.Document.Sequence.Tracks, midiTrack] };
        using var pipeline = await FramePipeline.LoadAsync(file with
        {
            Document = file.Document with { Sequence = sequence }
        }, default);
        var timeline = new TimelineEngine(sequence);
        var frame = file.Document.Range.Map(new(0, file.Document.FrameRate), timeline.Duration);
        var track = timeline.At(frame.SourceSeconds).Tracks.Single(t => t.Track.Id == midiTrack.Id);
        var sample = Assert.Single(track.Clips).SourceSeconds;
        var note = Assert.Single(pipeline.Performance(score.Id)!.Query(sample, sample + .01));
        Assert.True(note.IsActive(sample));
        Assert.Equal(.875, sample - note.Start, 6);
        var beat = pipeline.BeatAt(frame.SourceSeconds)!;
        Assert.Equal(2, beat.Beat);
    }

    [Fact]
    public async Task MultiVideoProjectReopensWithTwoNestedGraphBranchesAndIndependentRanges()
    {
        var destination = Environment.GetEnvironmentVariable("NANOVIDEO_TIMELINE_SAMPLE");
        var folder = destination ?? root.FullName;
        var source = Path.Combine(root.FullName, "校准信号.wav");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "anoisesrc=color=pink:seed=524:amplitude=0.08:duration=8:sample_rate=48000", "-af",
            "tremolo=f=1.4:d=0.96", source);
        var audio = NodeCatalog.Create("Audio", 20, 40);
        var waveform = NodeCatalog.Create("Waveform", 260, 40);
        var energy = NodeCatalog.Create("Energy", 260, 200);
        var backdrop = NodeCatalog.Create("Backdrop", 520, 40);
        var particles = NodeCatalog.Create("Particles", 520, 250);
        var blend = NodeCatalog.Create("Blend", 800, 40);
        var output = Subgraphs.Port(false, "画面输出", "Layer", 1060, 40);
        var graph = new NodeGraph([audio, waveform, energy, backdrop, particles, blend, output],
        [
            new(audio.Id, "audio", waveform.Id, "audio"), new(audio.Id, "audio", energy.Id, "audio"),
            new(waveform.Id, "series", backdrop.Id, "series"), new(energy.Id, "energy", backdrop.Id, "energy"),
            new(energy.Id, "energy", particles.Id, "energy"), new(backdrop.Id, "layer", blend.Id, "bottom"),
            new(particles.Id, "layer", blend.Id, "top"), new(blend.Id, "layer", output.Id, "value")
        ]);
        var wave = SubgraphExtraction.Extract(graph, graph.Nodes.Where(n => n.Kind is "Waveform" or "Energy")
            .Select(n => n.Id).ToHashSet(), "波形与响度");
        var atmosphere = SubgraphExtraction.Extract(wave.Parent, wave.Parent.Nodes.Where(n => n.Kind is "Backdrop" or "Subgraph")
            .Select(n => n.Id).ToHashSet(), "日蚀背景");
        var orbit = SubgraphExtraction.Extract(atmosphere.Parent, new HashSet<Guid> { particles.Id }, "星轨粒子");
        var generator = new GraphAsset(Guid.NewGuid(), "星轨日蚀", orbit.Parent) { Kind = GraphKind.Generator };
        var clip = new Clip(Guid.NewGuid(), "星轨日蚀", ClipKind.Effect, 0, 8)
        {
            Generator = new(Guid.NewGuid(), generator.Id)
        };
        var document = new ProjectDocument("星轨演示", 960, 540, new(30))
        {
            TimelineName = "完整画面", Graphs = [wave.Asset, atmosphere.Asset, orbit.Asset, generator],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "星轨", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectCreationService.Create(folder, document);
        file = ExportTools.AddAudioClip(file, source, 8);
        var original = file.Document.TimelineId;
        var excerpt = TimelineFiles.Create(file.Document, "原片选段", original, linked: true) with { Range = new(2, 6) };
        var vertical = TimelineFiles.Create(excerpt, "竖屏短版", original, linked: true) with
        {
            Range = new(2, 6, true), Width = 540, Height = 960
        };
        var saved = ProjectStore.Persist(file with { Document = TimelineFiles.Select(vertical, original) });
        var project = ProjectStore.Open(saved.Path);
        Assert.Equal(3, project.Document.Timelines.Length);
        Assert.Equal(4, project.Document.Graphs.Count(asset => asset.Kind == GraphKind.Generator));
        Assert.Equal(3, GraphReferences.Resolve(orbit.Parent, project.Document.Graphs).Length);
        Assert.Single(project.Document.Assets);
        var reel = ProjectStore.Open(Path.Combine(saved.DirectoryPath, "Assets/竖屏短版.nvtimeline"));
        Assert.Equal(540, reel.Document.Width);
        Assert.True(reel.Document.Range.RestartAnimation);
        var snippet = ProjectStore.Open(Path.Combine(saved.DirectoryPath, "Assets/原片选段.nvtimeline"));
        Assert.Equal(2, snippet.Document.Range.Start);
        Assert.False(snippet.Document.Range.RestartAnimation);
        using var pipeline = await FramePipeline.LoadAsync(snippet, default);
        Assert.Equal(4, pipeline.Duration);
        using var image = new SKBitmap(960, 540);
        using var canvas = new SKCanvas(image);
        var draw = await pipeline.EvaluateAsync(new(0, new(30)), default);
        draw(canvas);
        Assert.NotEqual(image.GetPixel(480, 270), image.GetPixel(280, 100));
    }

    private static async Task<SKBitmap> Render(FramePipeline pipe, int index)
    {
        var render = await pipe.EvaluateAsync(new FrameContext(index, new(24)), default);
        var bitmap = new SKBitmap(320, 180);
        using var canvas = new SKCanvas(bitmap);
        render(canvas);
        return bitmap;
    }

    public void Dispose()
    {
        root.Delete(true);
    }
}
