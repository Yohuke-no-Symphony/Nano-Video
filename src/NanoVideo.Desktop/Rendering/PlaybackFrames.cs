using System.Diagnostics;
using SkiaSharp;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Rendering;

/// <summary>Record drawing commands ahead of time and select the frame by audio time when the compositor acquires a canvas.</summary>
internal sealed class PlaybackFrames
{
    private readonly Lock gate = new();
    private readonly Queue<PlaybackFrame> pending = [];
    private PlaybackFrame? active;
    private MetalPlaybackCompositor? compositor;
    private (int Divisor, bool Simplified)? reported;
    private double drawSeconds;
    private double drawDeviation;
    private long generation = -1;

    internal static Task<SKPicture> PrepareAsync(PreviewRequest request, bool transparent = false,
        CancellationToken? seek = null) =>
        request.Pipeline.RecordPreviewAsync(request.Frame, request.Token, request.Profile, request.NextSourceFrame,
            seek: seek, transparent: transparent);

    internal SKPicture? CopyScrubFrame(PreviewRequest next)
    {
        var picture = CopyScrubFrame(next, out var texture);
        texture?.Dispose();
        return picture;
    }

    internal SKPicture? CopyScrubFrame(PreviewRequest next, out GpuTexture? texture)
    {
        texture = null;
        lock (gate)
        {
            if (active is null || next.ResumeFrom is not { } previous ||
                next.Profile is { OutputDivisor: not 1 } or { Simplified: true } ||
                !active.Request.MatchesFullScrub(next.Pipeline, next.Frame, previous, next.Token))
            {
                return null;
            }
            // The new queue owns an independent reference to the immutable drawing commands.
            var size = next.Pipeline.Size;
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(SKRect.Create(size.Width, size.Height)).DrawPicture(active.Picture);
            next.Sample?.AdoptScrub(active.Request.Profile);
            texture = active.Prepared?.Retain();
            return recorder.EndRecording();
        }
    }

    private double DrawLead => Math.Max(0, drawSeconds - 2 * drawDeviation);

    internal (long? Active, int Queued) Snapshot()
    {
        lock (gate)
        {
            return (active?.Request.Slot.Index, pending.Count);
        }
    }

    // A mirror can be one redraw behind the main window. Each visual tracks its own last slot.
    internal (long Slot, bool DueSoon)? PlaybackWindow(long current, double position, double refreshSeconds)
    {
        lock (gate)
        {
            if (generation != current)
            {
                return null;
            }
            var slot = active?.Request.Slot.Index ?? -1;
            var deadline = position + DrawLead;
            foreach (var entry in pending)
            {
                var next = entry.Request.Slot;
                if (!next.IsDue(deadline))
                {
                    // Request a refresh in time for the next compositor pass. Only Draw advances
                    // the queue and it always reads the device clock again when it gets a canvas.
                    return (slot, next.IsDue(deadline + Math.Min(refreshSeconds, next.Interval)));
                }
                slot = next.Index;
            }
            return (slot, false);
        }
    }

    internal bool NeedsRefresh(double position, bool limited)
    {
        lock (gate)
        {
            // Enqueueing also evicts expired frames. Present the active frame even if the queue head lies in the future.
            if (active is { Drawn: false } && active.Request.Slot.IsDue(position))
            {
                return true;
            }
            return pending.TryPeek(out var next) && (!limited || next.Request.Slot.IsDue(position + DrawLead));
        }
    }

    internal bool Enqueue(PreviewRequest request, SKPicture picture, double position, GpuTexture? texture = null)
    {
        TryEnqueue(request, picture, position, texture, null, out var due);
        return due;
    }

    // Only a UI handoff may replace the queue. An old completion cannot evict the new session.
    internal bool TryPublish(PreviewRequest request, SKPicture picture, double position, GpuTexture? texture,
        CancellationToken stopped) => TryEnqueue(request, picture, position, texture, stopped, out _);

    private bool TryEnqueue(PreviewRequest request, SKPicture picture, double position, GpuTexture? texture,
        CancellationToken? stopped, out bool due)
    {
        PlaybackFrame? retired;
        lock (gate)
        {
            if (stopped.HasValue && (generation != request.Generation ||
                stopped.Value.IsCancellationRequested || request.Token.IsCancellationRequested))
            {
                due = false;
                return false;
            }
            if (request.Generation != generation)
            {
                Clear();
                generation = request.Generation;
            }
            // An obscured window receives no draw callbacks. Release expired images and native buffers here too.
            request.Sample?.Submit(position);
            var entry = new PlaybackFrame(request, picture, texture);
            pending.Enqueue(entry);
            compositor?.Submit(entry, position);
            retired = Advance(position);
            // Advancing can expose a previously queued frame even when this submission is far ahead.
            due = active is { Drawn: false } && active.Request.Slot.IsDue(position);
        }
        retired?.Release();
        return true;
    }

    private PlaybackFrame? Advance(double deadline)
    {
        PlaybackFrame? retired = null;
        // Hold the last due frame when an intermediate frame is missing to avoid showing a future frame early.
        while (pending.TryPeek(out var next) && next.Request.Slot.IsDue(deadline))
        {
            active?.Request.Sample?.MarkDiscarded("expired");
            if (retired is null)
            {
                retired = active;
            }
            else
            {
                // Return buffers immediately for images skipped while catching up.
                active?.Release();
            }
            active = pending.Dequeue();
        }
        return retired;
    }

    internal PlaybackDraw Draw(SKCanvas canvas, GRContext? context, long current, Func<double> clock,
        Action<PreviewRequest>? report = null, bool trace = false)
    {
        var position = clock();
        var waiting = trace ? Stopwatch.GetTimestamp() : 0;
        long acquired;
        PlaybackFrame? retired = null;
        PlaybackFrame? borrowed = null;
        try
        {
            lock (gate)
            {
                acquired = trace ? Stopwatch.GetTimestamp() : 0;
                if (generation != current)
                {
                    return default;
                }
                // Estimate from faster frames. The mean would present faster frames before their audio interval.
                retired = Advance(position + DrawLead);
                if (active is null || active.Request.Token.IsCancellationRequested)
                {
                    return default;
                }
                borrowed = active;
                borrowed.Retain();
                var device = PreviewGpuCache.GetDevice(context);
                if (device != 0 && context is not null && borrowed.Request.Requested != 0 &&
                    borrowed.CanPrecompose && PlaybackFrame.FitsCanvas(canvas.TotalMatrix))
                {
                    var budget = context.GetResourceCacheLimit();
                    if (compositor is null)
                    {
                        compositor = new(device, budget);
                        foreach (var entry in pending)
                        {
                            compositor.Submit(entry, position);
                        }
                    }
                    else
                    {
                        compositor.SetBudget(budget);
                    }
                }
            }
            var request = borrowed.Request;
            var start = Stopwatch.GetTimestamp();
            var result = new PlaybackDraw(request.Sample?.Session ?? Guid.Empty, current, request.Slot.Index, borrowed.Prepared?.TraceId ?? 0,
                waiting, acquired, start);
            var sample = request.Sample;
            sample?.BeginDraw(position);
            var prepared = borrowed.Draw(canvas, context);
            if (sample is { Draws: 0 })
            {
                sample.PreparedTextureUsed = prepared;
            }
            sample?.Complete(context, destination => borrowed.Draw(destination, context), clock);
            var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
            var interval = request.Slot.Interval;
            // Predict from the first composition cost. Redrawing an uploaded texture is usually much cheaper.
            lock (gate)
            {
                if (generation == current && !borrowed.Drawn)
                {
                    borrowed.Drawn = true;
                    if (request.Requested == 0)
                    {
                        return result;
                    }
                    var quality = (request.Profile?.OutputDivisor ?? 1, request.Profile?.Simplified == true);
                    if (quality != reported)
                    {
                        reported = quality;
                        report?.Invoke(request);
                    }
                    // Composition is complete. Exclude diagnostic GPU waits from the lead time for the next frame.
                    if (prepared)
                    {
                        drawSeconds = 0;
                        drawDeviation = 0;
                        return result;
                    }
                    var cost = Math.Min(interval * 1.5, elapsed);
                    drawDeviation += (Math.Abs(cost - drawSeconds) - drawDeviation) / 8;
                    drawSeconds += (cost - drawSeconds) / 8;
                }
            }
            return result;
        }
        finally
        {
            borrowed?.Release();
            // The last release can return a whole image or native material buffer. Keep it outside the selection lock and drawing path.
            retired?.Release();
        }
    }

    internal void Clear()
    {
        lock (gate)
        {
            generation = -1;
            compositor?.Stop();
            compositor = null;
            active?.Request.Sample?.MarkDiscarded("cleared");
            active?.Release();
            active = null;
            while (pending.TryDequeue(out var entry))
            {
                entry.Request.Sample?.MarkDiscarded("cleared");
                entry.Release();
            }
            reported = null;
            drawSeconds = 0;
            drawDeviation = 0;
        }
    }
}
