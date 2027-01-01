using NanoVideo.Pipeline;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;
using NanoVideo.Graph;

namespace NanoVideo.Export.Tests;

public sealed class GroupedNotePipelineTests
{
    [Fact]
    public async Task EventScoreKeepsOffsetAndLongNotesWhenSeekingInTheTemplate()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var template = ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault("乐谱"));
            var midi = NodeCatalog.Create("Midi", 0, 0);
            var bars = NodeCatalog.Create("GroupedBars", 250, 0);
            var definition = new NoteGroupDefinition(Guid.NewGuid(), "第一组");
            var groups = NodeCatalog.Create("NoteGroups", 120, 0) with
            {
                GroupScheme = new(Guid.NewGuid(), "方案")
                {
                    Groups = [definition with { MatchNames = ["小号"] }]
                }
            };
            var output = Subgraphs.Port(false, "输出", "Layer", 500, 0);
            var graph = new GraphAsset(Guid.NewGuid(), "横条谱", new([midi, groups, bars, output],
            [
                new(midi.Id, "notes", groups.Id, "notes"), new(groups.Id, "result", bars.Id, "notes"), new(bars.Id, "layer", output.Id, "value")
            ])) { Kind = GraphKind.Generator };
            var events = Path.Combine(directory.FullName, "events.nvasset");
            await File.WriteAllTextAsync(events, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":10,"TrackNames":["小号"],"Notes":[{"Start":0,"End":9,"Track":0,"Pitch":60,"Velocity":0.62992126},{"Start":1,"End":2,"Track":0,"Pitch":72,"Velocity":0.94488189},{"Start":3,"End":4,"Track":0,"Pitch":64,"Velocity":0.551181102}],"BarCount":5}}""");
            var project = AssetCatalog.Import(template, events);
            var asset = project.Document.Assets.Single();
            var timelineMidi = new Track(Guid.NewGuid(), "事件谱", TrackKind.Standard)
            {
                Clips = [new(Guid.NewGuid(), "小号", ClipKind.Midi, .5, 10) { AssetId = asset.Id }]
            };
            var generator = new EffectInstance(Guid.NewGuid(), graph.Id)
            {
                Bindings = new() { [midi.Id.ToString("N")] = timelineMidi.Id }
            };
            var visual = new Track(Guid.NewGuid(), "演出", TrackKind.Standard)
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
            Assert.Equal(10.5, pipeline.Duration.TotalSeconds);
            var grouped = performance.Grouped(groups.GroupScheme);
            Assert.Equal(0, grouped.Groups.Single());
            Assert.Equal(definition.Id, grouped.Definitions.Single().Id);
            Assert.NotSame(grouped, performance.Grouped(null));
            Assert.Same(grouped.Rows, performance.Grouped(groups.GroupScheme).Rows);
            Assert.Same(grouped.Lanes, performance.Grouped(groups.GroupScheme).Lanes);
            Assert.NotSame(grouped.Lanes, grouped.Rows);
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
            var originalPixels = bitmap.Pixels;
            var custom = groups.GroupScheme with
            {
                Groups = [definition with { Name = "另一行", Color = 0xFFFF0000, MatchNames = ["小号"] }]
            };
            var alternate = generator with
            {
                Id = Guid.NewGuid(),
                GroupOverrides = new() { [groups.Id.ToString("N")] = custom }
            };
            var instance = visual.Clips.Single() with { Generator = alternate };
            var changed = sequence with { Tracks = [visual with { Clips = [instance] }, timelineMidi] };
            var edited = reopened with { Document = reopened.Document with { Sequence = changed } };
            ProjectStore.Save(edited);
            var updated = ProjectStore.Open(edited.Path);
            using var other = await FramePipeline.LoadAsync(updated, default);
            canvas.Clear();
            (await other.EvaluateAsync(new(120, new(60)), default))(canvas);
            Assert.False(originalPixels.SequenceEqual(bitmap.Pixels));
            Assert.Contains(bitmap.Pixels, p => p.Red > 200 && p.Green < 50 && p.Blue < 50);
            canvas.Clear();
            (await pipeline.EvaluateAsync(new(120, new(60)), default))(canvas);
            Assert.True(originalPixels.SequenceEqual(bitmap.Pixels));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
