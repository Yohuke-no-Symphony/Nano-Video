using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MusicDriverPipelineTests
{
    [Fact]
    public async Task SharedPulseStaysOnTheSourceClockAndBakingOneTargetDoesNotAffectOthers()
    {
        var root = Directory.CreateTempSubdirectory("nv-music-render-");
        var token = CancellationToken.None;
        var clock = new MusicController(Guid.NewGuid(), "节拍") { Beats = BeatMap.Manual(120, 0, 4), PulseSeconds = .2 };
        PropertyDriver Pulse(PropertyValue high) => new(Guid.NewGuid(), DriverOperation.Replace)
        {
            ControllerId = clock.Id, Output = nameof(MusicOutput.Pulse), Mapping = new() { OutputMax = high }
        };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, .25, 2)
        {
            Shape = new() { Fill = 0xFFFF0000 },
            Transform = new() { Opacity = .4 },
            Drivers = new()
            {
                ["Opacity"] = [Pulse(1)],
                ["Scale"] = [Pulse(new(1, 1)) with { Mapping = new() { OutputMin = .5, OutputMax = 1 } }],
                ["Glow"] = [Pulse(12)]
            }
        };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Shared pulse", 48, 32, new(60))
        {
            Sequence = new() { Controllers = [clock], Tracks = [track] },
            Range = new(.25, 2, true)
        };
        try
        {
            var project = ProjectCreationService.Create(root.FullName, document);
            project = ProjectStore.Open(project.Path);
            document = project.Document;
            using var pipeline = await FramePipeline.LoadAsync(project, token);
            var target = new PropertyReference(clip.Id, "Opacity");
            var inputs = pipeline.PropertyInputs(document);
            var pulse = inputs.At(.5);
            Assert.Equal(1, pulse.Evaluate(target).Value.X, 8);
            Assert.Equal(12, pulse.Read(clip.Id, "Glow").X, 8);
            Assert.Equal(new PropertyValue(1, 1), pulse.Read(clip.Id, "Scale"));
            Assert.Equal(.5, inputs.At(.6).Evaluate(target).Value.X, 8);
            async Task<SKColor> Pixel(long index)
            {
                var draw = await pipeline.EvaluateAsync(new(index, document.FrameRate), token);
                using var pixels = new SKBitmap(document.Width, document.Height);
                using var canvas = new SKCanvas(pixels);
                draw(canvas);
                return pixels.GetPixel(24, 16);
            }
            var bright = await Pixel(15);
            var dark = await Pixel(30);
            Assert.True(bright.Red > dark.Red + 100);
            Assert.Equal(bright, await Pixel(15));

            var sequence = await pipeline.BakeAsync(target, clip.Start, .1, .6, 60, token);
            Assert.True(pipeline.TryUpdateVisuals(document with { Sequence = sequence }));
            Assert.Equal(bright, await Pixel(15));
            sequence = DriverBake.SetKey(sequence, target, .25, 0);
            var withKey = document with { Sequence = sequence };
            Assert.True(pipeline.TryUpdateVisuals(withKey));
            Assert.Equal(dark, await Pixel(15));
            Assert.Equal(12, pipeline.PropertyInputs(withKey).At(.5).Read(clip.Id, "Glow").X, 8);
            Assert.Equal(bright, await Pixel(45));
            var rebaked = await pipeline.BakeAsync(target, clip.Start, .2, .45, 60, token);
            Assert.Equal(3, DriverBake.Get(rebaked, target).Count);
            Assert.True(pipeline.TryUpdateVisuals(document with { Sequence = rebaked }));
            Assert.Equal(bright, await Pixel(15));
            var restored = DriverBake.Restore(sequence, target);
            Assert.True(pipeline.TryUpdateVisuals(document with { Sequence = restored }));
            Assert.Equal(bright, await Pixel(15));
            var other = document.Sequence with { Controllers = [clock with { Beats = clock.Beats.SetFirst(.1, 4) }] };
            Assert.False(pipeline.TryUpdateVisuals(document with { Sequence = other }));
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await pipeline.BakeAsync(target, .25, 0, 1, 60, canceled.Token));
            Assert.Empty(document.Sequence.Tracks[0].Clips[0].Bakes);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
