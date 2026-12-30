using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class ShortSourceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-short-");

    [Fact]
    public async Task AShortCompositionHoldsItsLastChildFrameAtADifferentParentFrameRate()
    {
        var visual = new Clip(Guid.NewGuid(), "Color", ClipKind.Shape, 0, .1) { Shape = new() { Fill = 0xFFFF0000 } };
        var last = visual with { Id = Guid.NewGuid(), Start = .1, Shape = new() { Fill = 0xFF0000FF } };
        var source = new TimelineDocument(Guid.NewGuid(), "Child", "Assets/Child.nvtimeline", 64, 36, new(10))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Shape", TrackKind.Standard) { Clips = [visual, last] }] }
        };
        var host = new Clip(Guid.NewGuid(), "Instance", ClipKind.Empty, 0, 1);
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [host] }]
        };
        var main = new TimelineDocument(Guid.NewGuid(), "Main", "Assets/Main.nvtimeline", 64, 36, new(30))
        {
            Sequence = ClipComponents.ReplaceContent(sequence, host.Id,
                new CompositionContent { CompositionId = source.Id }, sourceDuration: .2)
        };
        var document = new ProjectDocument("Frozen child", 64, 36, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, source], Sequence = main.Sequence
        };
        var file = ProjectCreationService.Create(directory.FullName, document);
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        async Task<SKColor> Sample(int index)
        {
            var draw = await pipeline.EvaluateAsync(new(index, document.FrameRate), default);
            using var bitmap = new SKBitmap(document.Width, document.Height);
            using var canvas = new SKCanvas(bitmap);
            draw(canvas);
            return bitmap.GetPixel(32, 18);
        }
        Assert.True((await Sample(29)).Blue > 230);
        Assert.True((await Sample(1)).Red > 230);
        Assert.Equal(await Sample(3), await Sample(6));
    }

    [Fact]
    public async Task AShortReplacementHoldsTheLastVideoFrameAndStopsTheLongerAudioInPreviewAndExport()
    {
        var source = Path.Combine(directory.FullName, "source.mp4");
        await ExportTools.RunAsync("ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i",
            "color=red:size=64x36:duration=0.5:rate=10,drawbox=color=blue:t=fill:enable='gte(t,0.4)'",
            "-f", "lavfi", "-i", "sine=frequency=350:sample_rate=48000:duration=1",
            "-c:v", "mpeg4", "-c:a", "aac", source);
        var metadata = await MediaProbe.ReadAsync(source);
        Assert.Equal(.5, metadata.DurationSeconds, 6);
        Assert.True(metadata.HasAudio);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, source, true);
        var clip = new Clip(Guid.NewGuid(), "Original", ClipKind.Empty, 0, 1);
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] }]
        };
        var replacement = ClipComponents.ReplaceContent(sequence, clip.Id,
            new MovieContent { AssetId = asset.Id, IncludeAudio = metadata.HasAudio }, sourceDuration: metadata.DurationSeconds);
        var document = new ProjectDocument("Hold", 64, 36, new(10))
        {
            Sequence = replacement, Assets = [asset],
            Export = new(EncodeMode: HardwareMode.Cpu, DecodeMode: HardwareMode.Cpu)
        };
        var file = ProjectStore.Open(ProjectCreationService.Create(directory.FullName, document).Path);
        var restored = ClipComponents.GetClip(file.Document.Sequence, clip.Id);
        Assert.Equal(.5, restored.SourceDuration);
        Assert.True(restored.ExtendSource);
        using var pipeline = await FramePipeline.LoadAsync(file, default, decodeMode: HardwareMode.Cpu);
        Assert.Equal(1, pipeline.Duration);
        Assert.True(pipeline.Mix.Analyze(.2, 8).Energy > .01);
        Assert.Equal(0, pipeline.Mix.Analyze(.8, 8).Energy);
        async Task<SKColor> Frame(int index)
        {
            var draw = await pipeline.EvaluateAsync(new(index, document.FrameRate), default);
            using var bitmap = new SKBitmap(document.Width, document.Height);
            using var canvas = new SKCanvas(bitmap);
            draw(canvas);
            return bitmap.GetPixel(20, 20);
        }
        var last = await Frame(9);
        Assert.True(last.Blue > 230);
        Assert.True((await Frame(1)).Red > 230);
        Assert.Equal(last, await Frame(4));
        var output = Path.Combine(directory.FullName, "hold.mp4");
        await VideoExport.RunAsync(file, output, default);
        using var rendered = await VideoSource.OpenAsync(output, mode: HardwareMode.Cpu);
        Assert.Equal(1, rendered.DurationSeconds, 6);
        Assert.True((await rendered.GetFrameAsync(.9)).Bgra[0] > 220);
        using var audio = await AudioSource.LoadAsync(output);
        Assert.True(audio.Analyze(.2).Energy > .01);
        Assert.True(audio.Analyze(.8).Energy < .001);
    }

    public void Dispose() => directory.Delete(true);
}
