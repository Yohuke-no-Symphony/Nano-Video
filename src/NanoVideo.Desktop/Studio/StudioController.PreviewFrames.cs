using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private bool presenting;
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
        bool resumeScrub = false)
    {
        if (pipeline is not { } current)
        {
            return;
        }
        position = Math.Clamp(time, 0, current.Duration);
        transport.SetPosition(position);
        RefreshWindowViews();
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
        if (predict && playbackFrames.NeedsRefresh(position, scheduler.Limited))
        {
            preview.RefreshFrame();
        }
        if (dueChanged)
        {
            SequenceEditor.FrameReady(current);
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
        UpdateBeat();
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
            sample = new(sourceFrame, profile!);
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
                var picture = request.ResumeFrom.HasValue ? playbackFrames.CopyScrubFrame(request) : null;
                picture ??= playback
                    ? await Task.Run(() => PlaybackFrames.PrepareAsync(request, transparent: true, seek: seek?.Token), token)
                    : await RecordStoppedFrameAsync(request, seek?.Token ?? token);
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
                if (request.Generation != previewGeneration || token.IsCancellationRequested ||
                    seek?.IsCancellationRequested == true || playback && !player.IsPlaying && !priming)
                {
                    picture.Dispose();
                    continue;
                }
                PublishFrame(request, picture);
                if (playback && request.Generation == previewGeneration)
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

    private Task<SKPicture> RecordStoppedFrameAsync(PreviewRequest request, CancellationToken seek)
    {
        var ready = TakePreparedPreview(request);
        var token = request.Token;
        if (ready is null)
        {
            // Superseding a target can interrupt safe replay boundaries, never an in-flight script exchange.
            return Task.Run(() => request.Pipeline.RecordPreviewAsync(request.Frame, token, request.Profile,
                seek: seek, transparent: true), token);
        }
        return Task.Run(() =>
        {
            seek.ThrowIfCancellationRequested();
            using var recorder = new SKPictureRecorder();
            var size = request.Pipeline.Size;
            ready(recorder.BeginRecording(SKRect.Create(size.Width, size.Height)));
            return recorder.EndRecording();
        }, token);
    }

    private void PublishFrame(PreviewRequest request, SKPicture picture)
    {
        var offset = Document.Range.Start;
        double Time() => request.Requested == 0 ? request.Slot.Seconds :
            Volatile.Read(ref priming) ? Volatile.Read(ref position) : player.PositionSeconds - offset;
        request.Sample?.Submit();
        // Evaluate eligibility against the clock at submission, even if the UI ticker stalled during preparation.
        playbackFrames.Enqueue(request, picture, Time());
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
        // When capped, prefetch only queues frames. Invalidate on presentation deadlines to avoid redrawing at the display rate.
        if (scheduler.Limited && request.Generation == presentedGeneration &&
            request.Slot.Index > scheduler.Due)
        {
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
            if (scheduler.NeedsRecovery(request, now))
            {
                UpdatePosition(now, true, Stopwatch.GetElapsedTime(started).TotalSeconds);
            }
        }
        if (scheduler.NeedsRefill(position))
        {
            UpdatePosition(position, true);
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
