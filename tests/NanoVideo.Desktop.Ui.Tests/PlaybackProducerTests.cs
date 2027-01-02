using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackProducerTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-producer-");
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly FrameRate rate = new(60);

    private Task<FramePipeline> LoadAsync()
    {
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 2) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Playback", 8, 8, rate) { Sequence = new() { Tracks = [track] } };
        return FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
    }

    private PreviewRequest Prime(FramePipeline pipeline, PlaybackFrames frames, PreviewScheduler scheduler, int cap)
    {
        var cadence = PreviewCadence.Create(rate, cap, 0, pipeline.Duration);
        scheduler.Configure(cadence, true);
        var first = scheduler.Select(0, PreviewQuality.Full, false, false, 0, out _, priming: true)!.Value;
        var profile = new PreviewRender();
        var request = new PreviewRequest(pipeline, new(0, rate), token, 1, profile, new(0, profile), 1, false)
        {
            Slot = first.Slot
        };
        using var recorder = new SKPictureRecorder();
        recorder.BeginRecording(SKRect.Create(8, 8)).Clear(SKColors.Teal);
        frames.Enqueue(request, recorder.EndRecording(), 0);
        return request;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    public async Task AudioAdvancesIndependentOfDisplayAndStopsAtBoundedLead(int cap)
    {
        using var pipeline = await LoadAsync();
        var frames = new PlaybackFrames();
        var scheduler = new PreviewScheduler();
        var first = Prime(pipeline, frames, scheduler, cap);
        var cadence = PreviewCadence.Create(rate, cap, 0, pipeline.Duration);
        var seconds = 0d;
        using var producer = new PlaybackProducer(scheduler, frames, first, cadence, PreviewQuality.Full,
            false, () => Volatile.Read(ref seconds));
        scheduler.Invalidated += producer.Stop;
        var running = Task.Run(producer.RunAsync, token);
        var samples = new List<PreviewSample>();
        try
        {
            // The only external signal is the audio clock. No UI tick or render callback drains the queue.
            for (var slot = 0; slot <= cadence.SlotAt(1); slot++)
            {
                var position = slot * (double)cadence.Interval;
                Volatile.Write(ref seconds, position);
                var horizon = cadence.Horizon(position, true);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                while (frames.PlaybackWindow(1, 2, 0)?.Slot != horizon)
                {
                    Assert.False(running.IsCompleted, running.Exception?.ToString());
                    await Task.Delay(1, timeout.Token);
                }
                Assert.InRange(frames.Snapshot().Queued, 0, cap == 0 ? FramePipeline.PREVIEW_LEAD : FramePipeline.PREVIEW_BATCH);
                Assert.Equal(0, scheduler.Due);
            }
            Assert.True(scheduler.TrackDisplay(1));
            Assert.True(producer.PublishedCurrent(scheduler.Due));
            Assert.False(producer.PublishedCurrent(scheduler.Due));
            scheduler.Reset();
            await running.WaitAsync(TimeSpan.FromSeconds(5), token);
            producer.DrainSamples(samples.Add);
            var expected = Enumerable.Range(1, (int)cadence.Horizon(1, true)).Select(slot => cadence.SourceFrame(slot));
            Assert.Equal(expected, samples.Select(s => s.Index));
            Assert.All(samples, sample =>
            {
                Assert.True(sample.Background);
                Assert.Equal(1, sample.Render.OutputDivisor);
                Assert.False(sample.Render.Simplified);
                Assert.InRange(sample.PublicationStarted, sample.Requested, sample.Submitted);
                Assert.Equal(sample.RefillTarget == 0, sample.RefillWake == 0);
                Assert.True(sample.RefillWake <= sample.Requested);
                Assert.Equal(0, sample.Dispatched);
            });
        }
        finally
        {
            producer.Stop();
            await running;
            frames.Clear();
        }
    }

    [Fact]
    public async Task LateCompletionCannotRetireReplacementOrRepublishAfterClear()
    {
        using var pipeline = await LoadAsync();
        var frames = new PlaybackFrames();
        var request = Prime(pipeline, frames, new(), 0);
        using var recorder = new SKPictureRecorder();
        recorder.BeginRecording(SKRect.Create(8, 8)).Clear(SKColors.Red);
        using var late = recorder.EndRecording();
        var sample = new PreviewSample(1, new());
        request = request with { Sample = sample, Slot = new(1, rate) };
        try
        {
            Assert.False(frames.TryPublish(request with { Generation = 0 }, late, 0, null, token));
            Assert.False(frames.TryPublish(request, late, 0, null, new(true)));
            Assert.False(frames.TryPublish(request with { Token = new(true) }, late, 0, null, token));
            Assert.Equal((0L, 0), frames.Snapshot());
            frames.Clear();
            Assert.False(frames.TryPublish(request, late, 0, null, token));
            Assert.Equal(0, sample.Submitted);
            Assert.NotEqual(IntPtr.Zero, late.Handle);
        }
        finally
        {
            frames.Clear();
        }
    }

    [Fact]
    public async Task RepeatedPreemptionDoesNotStartSupersededEvaluations()
    {
        using var pipeline = await LoadAsync();
        var frames = new PlaybackFrames();
        var scheduler = new PreviewScheduler();
        var cadence = PreviewCadence.Create(rate, 0, 0, pipeline.Duration);
        for (var i = 0; i < 12; i++)
        {
            var first = Prime(pipeline, frames, scheduler, 0);
            using var producer = new PlaybackProducer(scheduler, frames, first, cadence, PreviewQuality.Full,
                false, () => 0, _ => scheduler.Invalidate());
            scheduler.Invalidated += producer.Stop;
            try
            {
                await Task.Run(producer.RunAsync, token).WaitAsync(TimeSpan.FromSeconds(5), token);
                var samples = new List<PreviewSample>();
                producer.DrainSamples(samples.Add);
                var sample = Assert.Single(samples);
                Assert.Equal("canceled", sample.DiscardReason);
                Assert.Equal(0, sample.Prepared);
                Assert.Equal(0, sample.Submitted);
                Assert.Equal((0L, 0), frames.Snapshot());
            }
            finally
            {
                scheduler.Invalidated -= producer.Stop;
                frames.Clear();
            }
        }
    }

    public void Dispose() => folder.Delete(true);
}
