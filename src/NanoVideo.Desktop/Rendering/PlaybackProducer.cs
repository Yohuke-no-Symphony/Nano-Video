using System.Collections.Concurrent;
using System.Diagnostics;
using NanoVideo.Core.Frames;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

// A session owns one sequential evaluator. Only the clock, publication queue and diagnostic
// samples cross threads. A slow window must not hold up the next evaluation or GPU completion.
internal sealed class PlaybackProducer : IDisposable
{
    private readonly PlaybackSubmissions submissions = new(GpuRenderSession.MaxPendingFrames);
    private readonly CancellationTokenSource stopped;
    private readonly PreviewScheduler scheduler;
    private readonly PlaybackFrames frames;
    private readonly PreviewRequest first;
    private readonly PreviewCadence cadence;
    private readonly PreviewQuality quality;
    private readonly bool simplified;
    private readonly Func<double?> clock;
    private readonly Action<PreviewSample>? configure;
    private readonly ConcurrentQueue<PreviewSample>? samples;
    private long published = -1;
    private long observed = -1;
    private Exception? failure;

    internal PlaybackProducer(PreviewScheduler scheduler, PlaybackFrames frames, PreviewRequest first,
        PreviewCadence cadence, PreviewQuality quality, bool simplified, Func<double?> clock,
        Action<PreviewSample>? configure = null)
    {
        this.scheduler = scheduler.ContinuePlayback();
        this.frames = frames;
        this.first = first;
        this.cadence = cadence;
        this.quality = quality;
        this.simplified = simplified;
        this.clock = clock;
        this.configure = configure;
        stopped = CancellationTokenSource.CreateLinkedTokenSource(first.Token);
        samples = first.Sample is null ? null : new();
    }

    internal int InFlight => submissions.InFlight;
    internal bool IsStopped => stopped.IsCancellationRequested;
    internal void Stop() => stopped.Cancel();
    public void Dispose() => stopped.Dispose();

    internal void DrainSamples(Action<PreviewSample>? observer)
    {
        while (samples is not null && samples.TryDequeue(out var sample))
        {
            observer?.Invoke(sample);
        }
    }

    internal bool PublishedCurrent(long due)
    {
        var previous = observed;
        observed = Volatile.Read(ref published);
        return previous < due && due <= observed;
    }

    internal async Task RunAsync()
    {
        try
        {
            await ProduceAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (IsStopped)
        {
            // Cancellation wakes the lead timer immediately.
        }
        finally
        {
            // Do not give the pipeline to the next request before its final texture is safe to retire.
            await submissions.Completion.ConfigureAwait(false);
        }
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }

    private async Task ProduceAsync()
    {
        var last = first.Slot.Index;
        var final = cadence.SlotAt(cadence.Duration);
        var full = quality == PreviewQuality.Full && !simplified;
        var recovery = 0d;
        long target = 0;
        long wake = 0;
        while (!IsStopped && clock() is { } position)
        {
            if (last >= final)
            {
                // Keep the final selection until the natural stop tick switches to paused mode.
                await Task.Delay(Timeout.Infinite, stopped.Token).ConfigureAwait(false);
                break;
            }
            if (cadence.Horizon(position, full) <= last)
            {
                var delay = cadence.RefillAt(last + 1, full) - position;
                var milliseconds = Math.Max(1, (int)Math.Ceiling(delay * 1000));
                if (samples is not null)
                {
                    target = Stopwatch.GetTimestamp() + milliseconds * Stopwatch.Frequency / 1000;
                }
                await Task.Delay(milliseconds, stopped.Token).ConfigureAwait(false);
                if (samples is not null)
                {
                    wake = Stopwatch.GetTimestamp();
                }
                continue;
            }
            if (scheduler.Select(position, quality, false, simplified, recovery, out _, refill: true) is not { } plan)
            {
                break;
            }
            last = plan.Slot.Index;
            var request = CreateRequest(plan, position);
            if (request.Sample is { } timing)
            {
                timing.RefillTarget = target;
                timing.RefillWake = wake;
                target = wake = 0;
            }
            SKPicture picture;
            GpuTexture? texture;
            try
            {
                (picture, texture) = await request.PrepareDisplayAsync(null, null, stopped.Token).ConfigureAwait(false);
            }
            catch
            {
                request.Sample?.MarkDiscarded(IsStopped ? "canceled" : "error");
                throw;
            }
            await submissions.Schedule(texture?.Ready ?? Task.CompletedTask,
                error => Publish(request, picture, texture, error)).ConfigureAwait(false);
            if (IsStopped || clock() is not { } now)
            {
                break;
            }
            recovery = scheduler.RecoveryDelay(request.Slot, now, Stopwatch.GetElapsedTime(request.Requested).TotalSeconds) ?? 0;
        }
    }

    private PreviewRequest CreateRequest(PreviewPlan plan, double position)
    {
        var profile = plan.OutputDivisor == 1 && !plan.Simplified && samples is null
            ? null : new PreviewRender(plan.OutputDivisor) { Simplified = plan.Simplified };
        PreviewSample? sample = null;
        if (samples is not null)
        {
            sample = new(plan.SourceFrame, profile!)
            {
                Background = true, Session = first.Sample!.Session, Generation = first.Generation, Slot = plan.Slot.Index,
                PrefetchLead = (int)(plan.Slot.Index - cadence.SlotAt(position)), Started = Stopwatch.GetTimestamp()
            };
            configure?.Invoke(sample);
            samples.Enqueue(sample);
        }
        return new(first.Pipeline, new FrameContext(plan.SourceFrame, cadence.Timeline), first.Token,
            first.Generation, profile, sample, Stopwatch.GetTimestamp(), plan.Adaptive)
        {
            Slot = plan.Slot, NextSourceFrame = cadence.NextSourceFrame(plan.Slot.Index)
        };
    }

    private void Publish(PreviewRequest request, SKPicture picture, GpuTexture? texture, Exception? error)
    {
        request.RecordCompletion(texture);
        if (error is null && !IsStopped && clock() is { } now &&
            frames.TryPublish(request, picture, now, texture, stopped.Token))
        {
            Volatile.Write(ref published, request.Slot.Index);
            if (request.Adaptive)
            {
                scheduler.Observe(request, request.Profile?.OutputDivisor ?? 1,
                    Stopwatch.GetElapsedTime(request.Requested).TotalSeconds);
            }
            return;
        }
        request.Discard(picture, texture, error is null ? "canceled" : "gpu-error");
        if (error is not null)
        {
            failure ??= error;
            Stop();
        }
    }
}
