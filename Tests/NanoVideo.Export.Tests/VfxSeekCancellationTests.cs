using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class VfxSeekCancellationTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-vfx-seek-");

    [Fact]
    public async Task OrderedParticleRecordingsReplayWithIdenticalPixelsWhileSimulationAdvances()
    {
        var clip = new Clip(Guid.NewGuid(), "Particles", ClipKind.Empty, 0, 3)
        {
            Effects = [new(Guid.NewGuid(), VfxPresets.All[2].Id) { Role = EffectRole.VisualEffect }]
        };
        var document = new ProjectDocument("Recordings", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "FX", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectCreationService.Create(directory.FullName, document);
        using var reference = await FramePipeline.LoadAsync(file, default);
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        Assert.True(pipeline.SupportsRecordedExport);
        Assert.False(pipeline.SupportsConcurrentFrames);
        var info = new SKImageInfo(320, 180, SKColorType.Bgra8888, SKAlphaType.Premul);
        async Task<SKPicture> Record(FrameContext frame, CancellationToken token)
        {
            using var recorder = new SKPictureRecorder();
            var target = recorder.BeginRecording(SKRect.Create(info.Width, info.Height));
            target.Clear(SKColors.Black);
            await pipeline.DrawExportAsync(frame, false, target, token);
            return recorder.EndRecording();
        }
        var render = OrderedFrames.FromRecordings<SKPicture>(Record, (_, picture) =>
        {
            using var bitmap = new SKBitmap(info);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Red);
            canvas.DrawPicture(picture);
            return bitmap.Bytes;
        });
        var plan = new ExportBufferPlan(1, Overlap: true, RasterParallelism: 3);
        var index = 0;
        byte[]? first = null;
        var animated = false;
        await foreach (var output in OrderedFrames.Render(document.FrameRate, 45, plan, render, default))
        {
            using var bitmap = new SKBitmap(info);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Black);
            await reference.DrawExportAsync(new(index++, document.FrameRate), false, canvas, default);
            Assert.True(output.Span.SequenceEqual(bitmap.Bytes));
            first ??= output.ToArray();
            animated |= !output.Span.SequenceEqual(first);
        }
        Assert.True(animated);
        Assert.Equal(45, index);
    }

    [Fact]
    public async Task SupersedingHistoricalSamplesStopsBeforeTheNextCallAndKeepsTheWorker()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Emission", """
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Timing/Emission")]
            public sealed class Emission
            {
                [Output("amount", "Amount")]
                public double Amount { get; private set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    if (frame.SourceSeconds == 0)
                    {
                        Debug.Log("history");
                    }
                    Amount = 8 + frame.SourceSeconds;
                }
            }
            """, []) { Path = "Assets/Emission.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id);
        var graph = VfxPresets.All[2];
        var rate = Subgraphs.Ports(graph).Single(p => VfxPresets.PortId(graph, p) == "VfxRate");
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Role = EffectRole.VisualEffect,
            Drivers = new()
            {
                [rate.Id] = [new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "amount" }]
            }
        };
        var clip = new Clip(Guid.NewGuid(), "Particles", ClipKind.Empty, 0, 3)
        {
            Components = [component], Effects = [effect]
        };
        var file = ProjectCreationService.Create(directory.FullName, new ProjectDocument("Seek", 100, 60, new(30))
        {
            Scripts = [script],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "FX", TrackKind.Standard) { Clips = [clip] }] }
        });
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        using var seek = new CancellationTokenSource();
        pipeline.ScriptLogged += log =>
        {
            if (log.Message == "history")
            {
                seek.Cancel();
            }
        };
        var fps = file.Document.FrameRate;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pipeline.RecordPreviewAsync(new(60, fps), default, new(4), seek: seek.Token));
        // The requested frame and the first historical sample have both completed.
        Assert.Equal(2, pipeline.ComponentRequestCount);
        using var reference = await FramePipeline.LoadAsync(file, default, true);
        for (var index = 0; index <= 4; ++index)
        {
            using var expected = await reference.RecordPreviewAsync(new(index, fps), default, null);
            if (index < 3)
            {
                continue;
            }
            using var actual = await pipeline.RecordPreviewAsync(new(index, fps), default, null,
                seek: CancellationToken.None);
            Assert.Equal(Pixels(expected), Pixels(actual));
        }
        Assert.True(pipeline.ComponentRequestCount > 2);
        Assert.Equal(1, pipeline.ComponentWorkerStarts);
    }

    private static byte[] Pixels(SKPicture picture)
    {
        using var pixels = new SKBitmap(100, 60);
        using var canvas = new SKCanvas(pixels);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawPicture(picture);
        return pixels.Bytes;
    }

    public void Dispose() => directory.Delete(true);
}
