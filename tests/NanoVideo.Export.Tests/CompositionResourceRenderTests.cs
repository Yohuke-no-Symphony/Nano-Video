using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class CompositionResourceRenderTests
{
    [Fact]
    public async Task ExtractedCurvesAndLayerStackRenderAtTheSameOriginalFramesAcrossTheWholeCut()
    {
        var root = Directory.CreateTempSubdirectory("nv-extraction-render-");
        try
        {
            var front = new Clip(Guid.NewGuid(), "Moving", ClipKind.Shape, 1.5, 2)
            {
                Shape = new() { Fill = 0xFFFF6611 }, Box = new(18, 32),
                Curves = [new("Position", [new(0, new Vector2(-32, 0)), new(2, new Vector2(32, 0))])]
            };
            var back = new Clip(Guid.NewGuid(), "Plate", ClipKind.Shape, 1, 3)
            {
                Shape = new() { Fill = 0xFF228855 }, Box = new(76, 46)
            };
            var baseLayer = new Clip(Guid.NewGuid(), "Base", ClipKind.Shape, 0, 5) { Shape = new() { Fill = 0xFF222233 } };
            var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Scene", 128, 72, new(24))
            {
                Sequence = new() { Tracks = [Track(front), Track(back), Track(baseLayer)] }
            });
            var plan = CompositionResources.Extract(project.Document, [front.Id, back.Id], null, "Title");
            var saved = ProjectStore.Persist(project with { Document = plan.Document });
            var reopened = ProjectStore.Open(saved.Path);
            using var original = await FramePipeline.LoadAsync(project, default);
            using var extracted = await FramePipeline.LoadAsync(reopened, default);
            Assert.Equal(original.Duration, extracted.Duration);
            var rendered = new HashSet<int>();
            foreach (var frame in new[] { 0, 23, 24, 35, 36, 48, 60, 72, 83, 84, 95, 96, 110 })
            {
                var expected = await Draw(original, frame);
                var actual = await Draw(extracted, frame);
                Assert.Equal(expected, actual);
                rendered.Add(Array.FindIndex(expected, color => color.Red == 255));
            }
            Assert.True(rendered.Count >= 4);
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static Track Track(Clip layer) => new(Guid.NewGuid(), layer.Name, TrackKind.Standard) { Clips = [layer] };

    private static async Task<SKColor[]> Draw(FramePipeline renderer, int index)
    {
        var draw = await renderer.EvaluateAsync(new(index, new(24)), default);
        using var image = new SKBitmap(renderer.Size.Width, renderer.Size.Height);
        using var canvas = new SKCanvas(image);
        draw(canvas);
        return image.Pixels;
    }
}
