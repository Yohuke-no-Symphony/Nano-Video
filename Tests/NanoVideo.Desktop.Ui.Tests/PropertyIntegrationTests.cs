using Avalonia;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PropertyIntegrationTests
{
    [AvaloniaFact]
    public async Task OutlineInspectorAndRenderUseOneOrderAndDraggingEditsOnlyTheBase()
    {
        var root = Directory.CreateTempSubdirectory("nv-property-integration-");
        var multiply = new PropertyDriver(Guid.NewGuid(), DriverOperation.Multiply) { Value = 1.2 };
        var add = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Value = .1 };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFFFF0000 },
            Transform = new() { Scale = new(.8, .8) },
            Drivers = new()
            {
                ["Scale"] = [multiply, add],
                ["Position"] = [new(Guid.NewGuid(), DriverOperation.Add) { Value = new(50, 0) }]
            }
        };
        var track = new Track(Guid.NewGuid(), "Cards", TrackKind.Standard) { Clips = [clip] };
        var original = new ProjectDocument("Drivers", 100, 100, new(30)) { Sequence = new() { Tracks = [track] } };
        try
        {
            var file = ProjectCreationService.Create(root.FullName, original);
            var loaded = ProjectStore.Open(file.Path);
            using var pipeline = await FramePipeline.LoadAsync(loaded, TestContext.Current.CancellationToken, true);
            var document = loaded.Document;
            var playback = new PlaybackViewModel();
            playback.Configure(document, pipeline.Duration);
            var editor = playback.Editor;
            editor.Pipeline = pipeline;
            editor.Show(document);
            editor.Select(new(track.Id, clip.Id));
            editor.Edited += next =>
            {
                document = next;
                editor.Show(next);
            };
            var row = new TimelineRow(track, 0, 0, false, clip, Property: "Scale");
            var result = editor.Result(row, out var issue);
            Assert.Null(issue);
            Assert.Equal(.8, result.Base.X);
            Assert.Equal(1.06, result.Value.X, 8);
            Assert.Equal(1.06, result.Value.Y, 8);
            Assert.Equal(2, result.Steps.Length);
            var outline = Assert.IsType<PreviewOutline>(PreviewOutline.Resolve(editor, new Size(100, 100), Matrix.Identity));
            Assert.Equal(1.06, outline.Value.Scale.X, 8);
            Assert.Equal(50, outline.Value.Position.X);
            using var pixels = new SKBitmap(100, 100);
            using var canvas = new SKCanvas(pixels);
            var draw = await pipeline.EvaluateAsync(new(0, document.FrameRate), TestContext.Current.CancellationToken);
            draw(canvas);
            Assert.Equal(SKColors.Red, pixels.GetPixel(75, 50));
            Assert.NotEqual(SKColors.Red, pixels.GetPixel(25, 50));
            editor.Transform(outline.Track, outline.Clip, outline.Value, outline.Value with { Position = new(60, 0) }, 0);
            Assert.Equal(10, document.Sequence.Tracks.Single().Clips.Single().Transform.Position.X);
            editor.SetDrivers(row, [add, multiply]);
            Assert.Equal(1.08, editor.Result(row, out _).Value.X, 8);
            Assert.Equal(60, editor.Properties()!.Transform(clip.Id).Position.X);
            Assert.True(pipeline.TryUpdateVisuals(document));
            var next = await pipeline.EvaluateAsync(new(0, document.FrameRate), TestContext.Current.CancellationToken);
            next(canvas);
            Assert.NotEqual(SKColors.Red, pixels.GetPixel(50, 50));
            editor.SetDrivers(row, []);
            Assert.Equal(.8, editor.Result(row, out _).Value.X, 8);
            Assert.Empty(document.Sequence.Tracks.Single().Clips.Single().Curves);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void LinkedPropertyUsesEachOwnerLocalTimeAndRejectsCyclesBeforeCommit()
    {
        var source = new Clip(Guid.NewGuid(), "source", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Glow = 5 }, Curves = [new("Glow", [new(0, 5), new(1, 9)])]
        };
        var target = new Clip(Guid.NewGuid(), "target", ClipKind.Shape, .5, 2)
        {
            Shape = new(), Drivers = new() { ["Glow"] = [new(Guid.NewGuid(), DriverOperation.Add)
                { Source = new(source.Id, "Glow") }] }
        };
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [source] },
                new(Guid.NewGuid(), "B", TrackKind.Standard) { Clips = [target] }]
        };
        var frame = new TimelineEngine(sequence).At(.5);
        Assert.Equal(7, frame.Layer(target, 0).Shape!.Glow, 8);
        var error = Assert.Throws<InvalidDataException>(() => PropertyBindings.Set(sequence, new(source.Id, "Glow"),
            [new(Guid.NewGuid(), DriverOperation.Add) { Source = new(target.Id, "Glow") }]));
        Assert.Contains("Glow", error.Message);
        Assert.Empty(source.Drivers);
    }
}
