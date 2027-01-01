using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class BlackboardRenderTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-overlay-");

    private static TimelineDocument Timeline(string name, TimelineBlackboard board, params Clip[] clips) =>
        new(Guid.NewGuid(), name, "", 64, 64, new(30))
        {
            Sequence = new()
            {
                Blackboard = board, Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = clips }]
            }
        };

    private ProjectFile Create()
    {
        var shape = new Clip(Guid.NewGuid(), "Ribbon", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFF0000FF }, Curves = [new("Opacity", [new(0, .1)])]
        };
        var color = new TimelineVariable(Guid.NewGuid(), "Color", BlackboardKind.Color, new() { Value = 0xFFFFFFFF });
        var fade = new TimelineVariable(Guid.NewGuid(), "Alpha", BlackboardKind.Number, new() { Value = .85 });
        var child = Timeline("Ribbon", new()
        {
            Variables = [color, fade],
            Bindings = [new(color.Id, new(new(shape.Id, "Fill"))), new(fade.Id, new(new(shape.Id, "Opacity")))]
        }, shape);
        var layer = new Clip(Guid.NewGuid(), "Inset", ClipKind.Composition, 0, 2) { CompositionId = child.Id };
        var tint = color with { Id = Guid.NewGuid() };
        var opacity = fade with { Id = Guid.NewGuid() };
        var overlay = Timeline("Transition", new()
        {
            Variables = [tint, opacity],
            Bindings =
            [
                new(tint.Id, new(new(layer.Id, TimelineBlackboard.Key(color.Id)))),
                new(opacity.Id, new(new(layer.Id, TimelineBlackboard.Key(fade.Id))))
            ]
        }, layer);
        var key = TimelineBlackboard.Key(opacity.Id);
        var first = new Clip(Guid.NewGuid(), "Red", ClipKind.Composition, 0, 1)
        {
            CompositionId = overlay.Id, BlackboardInputs = new() { [tint.Id] = new() { Value = 0xFFFF0000 } },
            Curves = [new(key, [new(0, 1), new(1, 0)])],
            Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 }] }
        };
        var second = new Clip(Guid.NewGuid(), "Green", ClipKind.Composition, 1, 1)
        {
            CompositionId = overlay.Id, BlackboardInputs = new()
            {
                [tint.Id] = new() { Value = 0xFF00FF00 }, [opacity.Id] = new() { Value = .75 }
            }
        };
        var main = Timeline("Main", new(), first, second);
        var document = new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, overlay, child], Sequence = main.Sequence
        };
        return ProjectCreationService.Create(root.FullName, document);
    }

    [Fact]
    public async Task ParentCurvesAndDriversFlowThroughTwoBoardsAndAreIsolatedOverSeeks()
    {
        var file = ProjectStore.Open(Create().Path);
        var document = file.Document;
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        async Task<SKColor> Pixel(int frame)
        {
            var draw = await pipeline.EvaluatePreviewAsync(new(frame, document.FrameRate), default, null, true);
            using var image = new SKBitmap(64, 64);
            using var canvas = new SKCanvas(image);
            canvas.Clear(SKColors.Transparent);
            draw(canvas);
            return image.GetPixel(32, 32);
        }
        var red = await Pixel(0);
        Assert.InRange(red.Alpha, 126, 129);
        Assert.Equal(255, red.Red);
        var green = await Pixel(32);
        Assert.Equal(255, green.Green);
        Assert.InRange(green.Alpha, 190, 193);
        Assert.InRange((await Pixel(15)).Alpha, 62, 65);
        Assert.Equal(green, await Pixel(30));
        Assert.Equal(red, await Pixel(0));
        var second = document.Sequence.Tracks[0].Clips[1];
        var fade = TimelineBlackboardEditor.InputFields(document, second).Single(f => f.Label == "Alpha").Variable!;
        var sequence = TimelineBlackboardEditor.SetInput(document, second.Id, fade.Id, new() { Value = .25 });
        Assert.True(pipeline.TryUpdateVisuals(document with { Sequence = sequence }));
        Assert.InRange((await Pixel(32)).Alpha, 62, 65);
        Assert.Equal(red, await Pixel(0));
    }

    [Fact]
    public async Task OuterMaskAndOpacityBlendTheSameSourceOverAnIndependentLayer()
    {
        var file = Create();
        var document = file.Document;
        var track = document.Sequence.Tracks[0];
        var red = track.Clips[0] with
        {
            Mask = new() { Width = 24, Height = 24 }, Transform = new() { Opacity = .5 }
        };
        var green = track.Clips[1] with { Start = 0 };
        var background = new Clip(Guid.NewGuid(), "Backdrop", ClipKind.Shape, 0, 1)
        {
            Shape = new() { Fill = 0xFF0000FF }
        };
        var sequence = document.Sequence with
        {
            Tracks =
            [
                track with { Clips = [red] },
                new(Guid.NewGuid(), "Green", TrackKind.Standard) { Clips = [green] },
                new(Guid.NewGuid(), "Blue", TrackKind.Standard) { Clips = [background] }
            ]
        };
        using var pipeline = await FramePipeline.LoadAsync(file with { Document = document with { Sequence = sequence } }, default);
        var draw = await pipeline.EvaluateExportAsync(new(0, document.FrameRate), true, default);
        using var image = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(image);
        canvas.Clear(SKColors.Transparent);
        draw(canvas);
        var inside = image.GetPixel(32, 32);
        var outside = image.GetPixel(6, 6);
        Assert.Equal(255, inside.Alpha);
        Assert.InRange(inside.Red, 62, 66);
        Assert.InRange(inside.Green, 141, 146);
        Assert.InRange(inside.Blue, 46, 50);
        Assert.Equal(0, outside.Red);
        Assert.InRange(outside.Green, 189, 193);
        Assert.InRange(outside.Blue, 62, 66);
    }

    [Theory]
    [InlineData(VideoCodec.ProRes4444, false)]
    [InlineData(VideoCodec.ProRes4444Xq, true)]
    public async Task NestedAlphaSurvivesMovEncodingAndDecoding(VideoCodec codec, bool retained)
    {
        var file = Create();
        var version = retained ? (await new ProjectVersions(file).SaveAsync("Overlay")).Id : null;
        var output = Path.Combine(root.FullName, "alpha.mov");
        var settings = new VideoExportSettings(new(64, 64), new(30), new(0, .1))
        {
            Codec = codec, Container = VideoContainer.Mov, EncodeMode = HardwareMode.Cpu, Alpha = true
        };
        await VideoExport.RunAsync(file, output, default, versionId: version, outputSettings: settings);
        var raw = Path.Combine(root.FullName, "frames.rgba");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output, "-map", "0:v", "-pix_fmt", "rgba", "-f", "rawvideo", raw);
        var bytes = File.ReadAllBytes(raw);
        Assert.Equal(64 * 64 * 4 * 3, bytes.Length);
        var offset = (32 * 64 + 32) * 4;
        Assert.InRange(bytes[offset], 240, 255);
        Assert.InRange(bytes[offset + 3], 125, 131);
    }

    public void Dispose() => root.Delete(true);
}
