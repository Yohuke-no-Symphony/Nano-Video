using SkiaSharp;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Timeline;
using VisualMusic.Graph;

namespace VisualMusic.Export.Tests;

public sealed class MarchPipelineTests
{
    [Fact]
    public async Task EventScoreKeepsOffsetAndLongNotesWhenSeekingInTheTemplate()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var template = ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault("乐谱"));
            var midi = NodeCatalog.Create("Midi", 0, 0);
            var bars = NodeCatalog.Create("MarchBars", 250, 0);
            var output = Subgraphs.Port(false, "输出", "Layer", 500, 0);
            var graph = new GraphAsset(Guid.NewGuid(), "横条谱", new([midi, bars, output],
            [
                new(midi.Id, "notes", bars.Id, "notes"), new(bars.Id, "layer", output.Id, "value")
            ])) { Kind = GraphKind.Generator };
            var events = Path.Combine(directory.FullName, "events.json");
            await File.WriteAllTextAsync(events, """
                {"duration":10,"bpm":120,"beatsPerBar":4,"bars":5,
                 "tracks":[{"name":"小号","notes":[[0,9,60,80],[1,2,72,120],[3,4,64,70]]}]}
                """);
            var project = AssetCatalog.Import(template, events);
            var asset = project.Document.Assets.Single() with { MarchGroups = [2] };
            var timelineMidi = new Track(Guid.NewGuid(), "事件谱", TrackKind.Midi)
            {
                Clips = [new(Guid.NewGuid(), "小号", ClipKind.Midi, .5, 10) { AssetId = asset.Id }]
            };
            var generator = new EffectInstance(Guid.NewGuid(), graph.Id)
            {
                Bindings = new() { [midi.Id.ToString("N")] = timelineMidi.Id }
            };
            var visual = new Track(Guid.NewGuid(), "演出", TrackKind.Visual)
            {
                Clips = [new(Guid.NewGuid(), "音符", ClipKind.Effect, 0, 10.5) { Generator = generator }]
            };
            var sequence = new TimelineSequence { Tracks = [visual, timelineMidi] };
            project = project with { Document = project.Document with { Sequence = sequence, Graphs = [graph], Assets = [asset] } };
            ProjectStore.Save(project);
            var reopened = ProjectStore.Open(project.Path);
            var engine = new TimelineEngine(reopened.Document.Sequence);
            double Source(double time) => engine.At(time).Tracks.Single(t => t.Track.Id == timelineMidi.Id)
                .Clips.Single().SourceSeconds;
            using var pipeline = await FramePipeline.LoadAsync(reopened, default);
            var performance = Assert.IsType<ScorePerformance>(pipeline.Performance(asset.Id));
            Assert.Equal(10.5, pipeline.Duration);
            Assert.Equal(2, performance.Groups.Single());
            Assert.Equal(0, performance.Score.Bars[0]);
            Assert.Equal(0, Source(.5));
            Assert.Equal(60, performance.Query(Source(8), Source(9)).Single().Pitch);
            Assert.Equal(2, performance.Query(Source(1.5), Source(2.5)).Length);
            Assert.Empty(performance.Query(Source(9.5), Source(10)));
            using var bitmap = new SKBitmap(1920, 1080);
            using var canvas = new SKCanvas(bitmap);
            var frame = await pipeline.EvaluateAsync(new(120, new(60)), default);
            frame(canvas);
            Assert.Contains(bitmap.Pixels, color => color.Green > 100);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
