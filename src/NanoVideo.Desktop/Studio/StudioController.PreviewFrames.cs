using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private bool presenting;
    private readonly PlaybackSubmissions submissions = new(GpuRenderSession.MaxPendingFrames);
    private readonly Guid previewSession = Guid.NewGuid();
    private PreviewRequest? activeScrub;
    private long presentedGeneration = -1;
    internal event Action<PreviewSample>? PreviewRequested;

    private void RefreshPreviewSettings()
    {
        if (frameLifetime is null)
        {
            scheduler.ResetQuality();
            return;
        }
        if (transport.Playing || scrubbing)
        {
            scheduler.Reset();
            if (scrubbing)
            {
                previewGeneration++;
            }
        }
        else
        {
            scheduler.ResetQuality();
        }
        VideoTime now = player.IsPlaying ? player.PositionSeconds - Document.Range.Start : position;
        UpdatePosition(now, transport.Playing);
    }

    private void UpdatePosition(VideoTime time, bool predict = false, double recoverySeconds = 0,
        bool resumeScrub = false, bool refill = false)
    {
        if (pipeline is not { } current)
        {
            return;
        }
        if (!refill)
        {
            position = Math.Clamp(time, 0, current.Duration);
            transport.SetPosition(position);
            RefreshWindowViews();
        }
        var cadence = PreviewCadence.Create(Document.FrameRate, predict ? transport.PreviewFrameRate : 0,
            Document.Range.Start, current.Duration);
        var previousGeneration = previewGeneration;
        if (scheduler.Configure(cadence, predict))
        {
            previewGeneration++;
            if (!resumeScrub)
            {
                playbackFrames.Clear();
            }
        }
        var next = scheduler.Select(position, transport.Quality, scrubbing, transport.ShouldSimplify(scrubbing),
            recoverySeconds, out var dueChanged, priming);
        if (!refill && predict && playbackFrames.NeedsRefresh(position, scheduler.Limited))
        {
            preview.RefreshFrame();
        }
        if (dueChanged)
        {
            SequenceEditor.FrameReady(current);
        }
        if (!refill && (dueChanged || next.HasValue))
        {
            UpdateBeat();
        }
        if (next is not { } plan)
        {
            return;
        }
        if (plan.Invalidate)
        {
            previewGeneration++;
        }
        var interactive = scrubbing && !predict && dragDocument is null && preparedPreview is null;
        var token = frameLifetime?.Token ?? default;
        var full = plan is { OutputDivisor: 1, Simplified: false };
        // With a playback cap the current slot can start before the released source frame.
        // Keep the exact landing in that slot and follow the normal cadence from the next one.
        var sourceFrame = resumeScrub && full && cadence.Limited
            ? cadence.Timeline.FrameAt(position, cadence.Start, cadence.Duration) : plan.SourceFrame;
        var frame = new FrameContext(sourceFrame, cadence.Timeline);
        var reuse = (interactive || resumeScrub) && full &&
            seeking is { IsCancellationRequested: false } && !plan.Invalidate &&
            activeScrub is { } active && active.MatchesFullScrub(current, frame, previousGeneration, token);
        if (interactive && reuse)
        {
            // The playhead returned to the exact in-flight frame. Drop the pending detour.
            scheduler.Pending = null;
            return;
        }
        if (!reuse && (resumeScrub || previousGeneration != previewGeneration ||
            plan.CancelSeek && (!interactive || activeScrub?.Generation != previewGeneration)))
        {
            seeking?.Cancel();
        }
        PreviewSample? sample = null;
        var profile = plan.OutputDivisor == 1 && !plan.Simplified && PreviewRequested is null
            ? null : new PreviewRender(plan.OutputDivisor) { Simplified = plan.Simplified, Exact = plan.Exact };
        if (PreviewRequested is { } observe)
        {
            sample = new(sourceFrame, profile!)
            {
                Session = previewSession, Generation = previewGeneration, Slot = plan.Slot.Index
            };
            observe(sample);
        }
        scheduler.Pending = new(current, frame, token,
            previewGeneration, profile, sample, predict ? Stopwatch.GetTimestamp() : 0, plan.Adaptive)
        {
            Slot = plan.Slot,
            InteractiveSeek = interactive,
            ResumeFrom = resumeScrub && full ? previousGeneration : null,
            ReuseActiveScrub = reuse,
            NextSourceFrame = cadence.NextSourceFrame(plan.Slot.Index)
        };
        if (presenting)
        {
            return;
        }
        presenting = true;
        if (scrubbing)
        {
            // Coalesce input from the same dispatch cycle. Repeatedly canceling active script calls would restart the worker.
            Dispatcher.UIThread.Post(() => _ = PresentAsync(), DispatcherPriority.Background);
        }
        else
        {
            _ = PresentAsync();
        }
    }

    private async Task PresentAsync()
    {
        while (scheduler.Pending is { } request)
        {
            scheduler.Pending = null;
            if (request.Sample is { } sample)
            {
                sample.Started = Stopwatch.GetTimestamp();
            }
            var token = request.Token;
            using var seek = !transport.Playing || request.ResumeFrom.HasValue
                ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
            seeking = seek;
            activeScrub = request.InteractiveSeek ? request : null;
            if (seek is not null && !waitingForFirstFrame && !seekHint.IsEnabled)
            {
                seekHint.Start();
            }
            try
            {
                var playback = request.Requested != 0;
                var started = playback ? Stopwatch.GetTimestamp() : 0;
                GpuTexture? texture = null;
                var picture = request.ResumeFrom.HasValue ? playbackFrames.CopyScrubFrame(request, out texture) : null;
                if (picture is null)
                {
                    var target = request;
                    var ready = TakePreparedPreview(target);
                    // The worker owns the candidate even when cancellation wins the race to start it.
                    (picture, texture) = await Task.Run(() => PrepareAsync(target, seek?.Token, ready));
                    if (request.Sample is { } dispatched)
                    {
                        dispatched.Dispatched = Stopwatch.GetTimestamp();
                    }
                }
                if (seek is not null && texture is not null)
                {
                    // Keep the active seek adoptable while the GPU is finishing the exact release frame.
                    try
                    {
                        await texture.Ready;
                    }
                    catch
                    {
                        texture.ReleaseFrame(picture);
                        throw;
                    }
                }
                if (!playback && scheduler.Pending is { ReuseActiveScrub: true } resumed)
                {
                    // Only the playback clock and queue generation changed on release. Adopt the
                    // finished recording into the new slot before refilling the audio lead.
                    scheduler.Pending = null;
                    resumed.Sample?.AdoptScrub(request.Profile);
                    request = resumed with { Profile = request.Profile };
                    playback = true;
                    started = resumed.Requested;
                    if (request.Sample is { } adopted)
                    {
                        adopted.Started = started;
                    }
                }
                if (playback && seek is null)
                {
                    // Only one evaluation runs at a time. Publication can overlap the next evaluation.
                    await ScheduleFrameAsync(request, picture, texture);
                }
                else
                {
                    CompleteFrame(request, picture, texture, null, seek?.IsCancellationRequested == true);
                }
                if (playback && priming && scheduler.Pending is null && !scheduler.NeedsRefill(position))
                {
                    // Start the audio clock only once all primed frames have become visible to the queue.
                    await submissions.Completion;
                }
                if (playback && request.Generation == previewGeneration && !token.IsCancellationRequested)
                {
                    RefillPreview(request, started);
                }
            }
            catch (OperationCanceledException) when (seek?.IsCancellationRequested == true || token.IsCancellationRequested)
            {
                // The next seek can reuse completed simulation steps.
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested && request.Generation == previewGeneration && scheduler.Pending is null)
                {
                    SequenceEditor.FrameReady(request.Pipeline);
                }
                ShowFrameError(request, error);
            }
            finally
            {
                activeScrub = null;
                seeking = null;
            }
        }
        seekHint.Stop();
        transport.RebuildingFrame = false;
        presenting = false;
    }

    private Task ScheduleFrameAsync(PreviewRequest request, SKPicture picture, GpuTexture? texture) =>
        submissions.Schedule(texture?.Ready ?? Task.CompletedTask,
            failure => CompleteFrame(request, picture, texture, failure));

    private static async Task<(SKPicture Picture, GpuTexture? Texture)> PrepareAsync(PreviewRequest request,
        CancellationToken? seek, SKPicture? candidate)
    {
        if (request.Sample is { } sample)
        {
            sample.WorkerStarted = Stopwatch.GetTimestamp();
        }
        var result = await request.Pipeline.PrepareDisplayAsync(request.Frame, request.Token, request.Profile,
            request.Requested == 0 ? null : request.NextSourceFrame, seek, candidate).ConfigureAwait(false);
        if (request.Sample is { } prepared)
        {
            prepared.Prepared = Stopwatch.GetTimestamp();
        }
        return result;
    }

    private void CompleteFrame(PreviewRequest request, SKPicture picture, GpuTexture? texture,
        Exception? failure, bool superseded = false)
    {
        if (request.Sample is { } sample && texture is not null && !sample.ReusedScrub)
        {
            sample.GpuReady = texture.ReadyAt;
            sample.UsesCompletionSignal = texture.UsesCompletionSignal;
        }
        if (failure is not null || superseded || request.Generation != previewGeneration ||
            request.Token.IsCancellationRequested || request.Requested != 0 && !player.IsPlaying && !priming)
        {
            if (texture is null)
            {
                picture.Dispose();
            }
            else
            {
                texture.ReleaseFrame(picture);
            }
            if (failure is not null)
            {
                ShowFrameError(request, failure);
            }
            return;
        }
        try
        {
            PublishFrame(request, picture, texture);
        }
        catch (Exception error)
        {
            ShowFrameError(request, error);
        }
    }

    private void PublishFrame(PreviewRequest request, SKPicture picture, GpuTexture? texture)
    {
        var offset = Document.Range.Start;
        double Time() => request.Requested == 0 ? request.Slot.Seconds :
            Volatile.Read(ref priming) ? Volatile.Read(ref position) : player.PositionSeconds - offset;
        var now = Time();
        request.Sample?.Submit(now);
        // Evaluate eligibility against the clock at submission, even if the UI ticker stalled during preparation.
        playbackFrames.Enqueue(request, picture, now, texture);
        if (request.Requested == 0 || request.Slot.Index == scheduler.Due)
        {
            SequenceEditor.FrameReady(request.Pipeline);
        }
        if (waitingForFirstFrame)
        {
            waitingForFirstFrame = false;
            transport.EmptyPreview = "";
        }
        var divisor = request.Profile?.OutputDivisor ?? 1;
        if (request.Requested == 0)
        {
            // Unbuffered positions are due immediately. Buffered playback can present a different queued frame.
            transport.PreviewDivisor = divisor;
            transport.ShowingSimplified = request.Profile?.Simplified == true;
        }
        transport.RebuildingFrame = false;
        seekHint.Stop();
        if (request.Requested != 0 && request.Adaptive)
        {
            scheduler.Observe(request, divisor, Stopwatch.GetElapsedTime(request.Requested).TotalSeconds);
        }
        // The render callback picks a frame by audio time. Reuse it across a generation and let
        // the display ticker invalidate prefetched frames instead of repainting the current one.
        if (request.Requested != 0 && request.Generation == presentedGeneration)
        {
            if (request.Slot.Index <= scheduler.Due ||
                !scheduler.Limited && request.Slot.Seconds <= now + request.Slot.Interval)
            {
                preview.RefreshFrame();
            }
            return;
        }
        presentedGeneration = request.Generation;
        preview.Present(request.Pipeline.Size, (canvas, context) =>
        {
            if (request.Token.IsCancellationRequested || request.Generation != Volatile.Read(ref previewGeneration))
            {
                return;
            }
            try
            {
                playbackFrames.Draw(canvas, context, request.Generation, Time, ReportDisplayedQuality);
            }
            catch (Exception error)
            {
                Dispatcher.UIThread.Post(() => ShowFrameError(request, error));
            }
        });
    }

    private void ReportDisplayedQuality(PreviewRequest displayed)
    {
        var divisor = displayed.Profile?.OutputDivisor ?? 1;
        var simplified = displayed.Profile?.Simplified == true;
        Dispatcher.UIThread.Post(() =>
        {
            if (!displayed.Token.IsCancellationRequested && displayed.Generation == previewGeneration)
            {
                transport.PreviewDivisor = divisor;
                transport.ShowingSimplified = simplified;
            }
        });
    }

    private void RefillPreview(PreviewRequest request, long started)
    {
        if (!scheduler.Buffered || !priming && !player.IsPlaying)
        {
            return;
        }
        var offset = Document.Range.Start;
        if (!priming)
        {
            var now = player.PositionSeconds - offset;
            var elapsed = Stopwatch.GetElapsedTime(started).TotalSeconds;
            if (scheduler.RecoveryDelay(request.Slot, now, elapsed) is { } delay)
            {
                UpdatePosition(now, true, delay);
            }
        }
        if (scheduler.NeedsRefill(position))
        {
            UpdatePosition(position, true, refill: true);
        }
        else if (priming && scheduler.Pending is null)
        {
            player.Play(request.Pipeline.Mix, position + offset, offset + request.Pipeline.Duration);
            priming = false;
            playbackTimer.Start(TopLevel.GetTopLevel(preview) ?? Window);
        }
    }

    private void ShowFrameError(PreviewRequest request, Exception error)
    {
        if (request.Token.IsCancellationRequested || request.Generation != previewGeneration)
        {
            return;
        }
        ReportFailure("Preview", error, Document.TimelineId);
        if (priming)
        {
            priming = false;
            transport.Playing = false;
            scheduler.Reset();
            playbackFrames.Clear();
        }
        if (waitingForFirstFrame)
        {
            transport.EmptyPreview = error.Message;
        }
    }
}
