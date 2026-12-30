using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class RenderSessionTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-session-");

    [Fact]
    public void ClosingInsideAnActiveCallbackCancelsEveryRequestBeforeReleasingExactlyOnce()
    {
        var releases = 0;
        using var session = new FrameSessionLifetime(() => releases++);
        using var first = session.Enter(default);
        using var request = new CancellationTokenSource();
        using var other = session.Enter(request.Token);
        using var callback = other.Token.Register(session.Dispose);
        request.Cancel();
        Assert.True(session.IsClosing);
        Assert.True(first.Token.IsCancellationRequested);
        Assert.True(other.Token.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => session.Enter(default));
        first.Dispose();
        Assert.Equal(0, releases);
        other.Dispose();
        other.Dispose();
        session.Dispose();
        Assert.Equal(1, releases);
    }

    [Fact]
    public async Task MultipleReadersCanRenderIndependentlyAndOldPicturesCannotDrawAfterRetirement()
    {
        var document = Document([TrackOf(Shape(0xFFFF0000))]);
        using var pipeline = await Load(document);
        Assert.True(pipeline.SupportsConcurrentFrames);
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
            Task.Run(async () => await Center(pipeline, index))));
        Assert.All(results, color => Assert.Equal(SKColors.Red, color));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipeline.EvaluateAsync(new(0, new(24)), new(true)));
        var pending = await pipeline.EvaluateAsync(new(1, new(24)), default);
        pipeline.Dispose();
        using var pixels = new SKBitmap(160, 80);
        using var canvas = new SKCanvas(pixels);
        canvas.Clear(SKColors.Magenta);
        pending(canvas);
        Assert.Equal(SKColors.Magenta, pixels.GetPixel(80, 40));
        Assert.False(pipeline.TryUpdateVisuals(document));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pipeline.EvaluateAsync(new(0, new(24)), default));
    }

    [Fact]
    public async Task SameTransitionProcessesBothClipEdgesAndAdjustmentCutWithTheBackdrop()
    {
        var graph = TransitionPresets.All[0];
        var red = Shape(0xFFFF0000) with
        {
            Effects =
            [
                ComponentCatalog.Get(EffectRole.Entrance).Create(Guid.NewGuid(), graph.Id) with { Duration = .5 },
                ComponentCatalog.Get(EffectRole.Exit).Create(Guid.NewGuid(), graph.Id) with { Duration = .5 }
            ]
        };
        using var edges = await Load(Document([TrackOf(red)]));
        Assert.InRange((await Center(edges, 0)).Red, (byte)0, (byte)20);
        Assert.InRange((await Center(edges, 6)).Red, (byte)120, (byte)140);
        Assert.Equal(SKColors.Red, await Center(edges, 12));
        Assert.Equal(await Center(edges, 6), await Center(edges, 42));
        var property = LogicGraphs.Create(GraphKind.Property, "Controller");
        var adjustment = new Clip(Guid.NewGuid(), "Adjust", ClipKind.Adjustment, 0, 1.5)
        {
            Effects =
            [
                ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid()) with { Enabled = false },
                ComponentCatalog.Get(EffectRole.PropertyGraph).Create(Guid.NewGuid(), property.Id),
                ComponentCatalog.Get(EffectRole.MaterialEffect).Create(Guid.NewGuid())
            ]
        };
        var blue = Shape(0xFF0000FF) with { Start = 1 };
        var track = TrackOf(adjustment, blue) with
        {
            Transitions = [new(Guid.NewGuid(), adjustment.Id, blue.Id, .5, new(Guid.NewGuid(), graph.Id))]
        };
        using var cut = await Load(Document([track, TrackOf(Shape(0xFFFF0000))]) with { Graphs = [property] });
        Assert.Equal(SKColors.Red, await Center(cut, 6));
        var middle = await Center(cut, 30);
        Assert.InRange(middle.Red, (byte)120, (byte)135);
        Assert.InRange(middle.Blue, (byte)120, (byte)135);
        Assert.Equal(SKColors.Blue, await Center(cut, 36));
        Assert.Equal(middle, await Center(cut, 30));
    }

    [Fact]
    public async Task ClusterMotionAndWholeLayerMotionComposeAndCanBeDisabledSeparately()
    {
        var slide = ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid());
        slide.VectorParameters["Amplitude"] = new(0, 0);
        slide.VectorParameters["Offset"] = new(9, 0);
        var wave = ComponentCatalog.Get(EffectRole.TextMotion).Create(Guid.NewGuid());
        wave.VectorParameters["Amplitude"] = new(0, 0);
        wave.VectorParameters["Offset"] = new(0, 5);
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2)
        {
            Text = new("A\u0301fi\nB") { FontSize = 20 }
        };
        async Task<(int X, int Y)> Origin(bool whole, bool clusters)
        {
            var current = clip with { Effects = [slide with { Enabled = whole }, wave with { Enabled = clusters }] };
            using var session = await Load(Document([TrackOf(current)]));
            using var bitmap = await Render(session, 6);
            var pixels = bitmap.Pixels.Select((color, index) => (color, index))
                .Where(pair => pair.color.Red > 150).Select(pair => pair.index).ToArray();
            Assert.NotEmpty(pixels);
            return (pixels.Min(i => i % bitmap.Width), pixels.Min(i => i / bitmap.Width));
        }
        var original = await Origin(false, false);
        Assert.Equal((original.X + 9, original.Y), await Origin(true, false));
        Assert.Equal((original.X, original.Y + 5), await Origin(false, true));
        Assert.Equal((original.X + 9, original.Y + 5), await Origin(true, true));
    }

    private static Clip Shape(uint color) => new(Guid.NewGuid(), "Rect", ClipKind.Shape, 0, 2)
    {
        Shape = new() { Fill = color }
    };

    private static Track TrackOf(params Clip[] clips) => new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = clips };

    private static ProjectDocument Document(Track[] tracks) => new("Test", 160, 80, new(24))
    {
        Sequence = new() { Tracks = tracks }
    };

    private Task<FramePipeline> Load(ProjectDocument document) =>
        FramePipeline.LoadAsync(new ProjectFile(Path.Combine(directory.FullName, "Test.nvproj"), document), default);

    private static async Task<SKBitmap> Render(IFrameSession session, int index)
    {
        var draw = await session.EvaluateAsync(new(index, new(24)), default);
        var bitmap = new SKBitmap(session.Size.Width, session.Size.Height);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap;
    }

    private static async Task<SKColor> Center(IFrameSession session, int index)
    {
        using var bitmap = await Render(session, index);
        return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
    }

    public void Dispose() => directory.Delete(true);
}
