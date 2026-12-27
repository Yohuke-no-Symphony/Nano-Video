using SkiaSharp;
using VisualMusic.Application.Projects;
using VisualMusic.Desktop.Playback;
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
            var template = ProjectStore.Open(Path.Combine(AppContext.BaseDirectory, "Templates", "Builtin", "环形频谱与横条谱.vmusic"));
            Assert.Empty(template.Document.Assets);
            Assert.Empty(GraphCompiler.Validate(template.Document.Graph!, true));
            var events = Path.Combine(directory.FullName, "events.json");
            await File.WriteAllTextAsync(events, """
                {"duration":10,"bpm":120,"beatsPerBar":4,"bars":5,
                 "tracks":[{"name":"小号","notes":[[0,9,60,80],[1,2,72,120],[3,4,64,70]]}]}
                """);
            var project = AssetCatalog.Import(template with { Path = Path.Combine(directory.FullName, "example.vmusic") }, events);
            var asset = project.Document.Assets.Single() with { OffsetSeconds = .5, MarchGroups = [2] };
            project = project with { Document = project.Document with { Assets = [asset] } };
            ProjectStore.Save(project);
            using var pipeline = await FramePipeline.LoadAsync(ProjectStore.Open(project.Path), default);
            var performance = Assert.IsType<ScorePerformance>(pipeline.Performance(asset.Id));
            Assert.Equal(10.5, pipeline.Duration);
            Assert.Equal(2, performance.Groups.Single());
            Assert.Equal(.5, performance.Score.Bars[0]);
            Assert.Equal(60, performance.Query(8, 9).Single().Pitch);
            Assert.Equal(2, performance.Query(1.5, 2.5).Length);
            Assert.Empty(performance.Query(9.5, 10));
            using var bitmap = new SKBitmap(1920, 1080);
            using var canvas = new SKCanvas(bitmap);
            var frame = await pipeline.EvaluateAsync(new(120, new(60)), default);
            frame(canvas);
            Assert.True(bitmap.GetPixel(960, 980).Green > 100);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
