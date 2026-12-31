using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private bool presenting;
    private long? activeScrubGeneration;
    private long presentedGeneration = -1;
    internal event Action<PreviewSample>? PreviewRequested;

    private void RefreshPreviewSettings()
    {
        if (frameLifetime is null || !transport.Playing && !scrubbing)
        {
            // Keep pending precise seeks when pausing.
            scheduler.ResetQuality();
            return;
        }
        scheduler.Reset();
        if (scrubbing)
        {
            previewGeneration++;
        }
        VideoTime now = player.IsPlaying ? player.PositionSeconds - Document.Range.Start : position;
        UpdatePosition(now, transport.Playing);
    }

    private void UpdatePosition(VideoTime time, bool predict = false, double recoverySeconds = 0)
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
        if (scheduler.Configure(cadence, predict))
        {
            previewGeneration++;
            playbackFrames.Clear();
        }
        var next = scheduler.Select(position, transport.Quality, scrubbing, transport.ShouldSimplify(scrubbing),
            current.CanScalePreview, recoverySeconds, out var dueChanged, priming);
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
        var interactive = scrubbing && !predict && dragDocument is null && preparedPreview is null &&
            plan.Divisor == 1 && !plan.Simplified;
        // Coalesce pending targets within a drag so the current frame can reach the screen.
        if (plan.CancelSeek && (!interactive || activeScrubGeneration != previewGeneration))
        {
            seeking?.Cancel();
        }
        UpdateBeat();
        PreviewSample? sample = null;
        var profile = plan.Divisor == 1 && !plan.Simplified ? null : new PreviewRender(plan.Divisor)
        {
            Simplified = plan.Simplified
        };
        if (PreviewRequested is { } observe)
        {
            sample = new(plan.SourceFrame, profile ??= new());
            observe(sample);
        }
        scheduler.Pending = new(current, new(plan.SourceFrame, cadence.Timeline), frameLifetime?.Token ?? default,
            previewGeneration, profile, sample, predict ? Stopwatch.GetTimestamp() : 0, plan.Adaptive)
        {
            Slot = plan.Slot,
            InteractiveSeek = interactive,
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
            var token = request.Token;
            using var seek = !transport.Playing ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
            seeking = seek;
            activeScrubGeneration = request.InteractiveSeek ? request.Generation : null;
            if (seek is not null && !waitingForFirstFrame && !seekHint.IsEnabled)
            {
                seekHint.Start();
            }
            try
            {
                var playback = request.Requested != 0;
                var started = playback ? Stopwatch.GetTimestamp() : 0;
                var picture = request.InteractiveSeek
                    ? await Task.Run(() => request.Pipeline.RecordPreviewAsync(request.Frame, token, request.Profile,
                        seek: seek?.Token ?? token, transparent: true), token)
                    : playback ? await Task.Run(() => PlaybackFrames.PrepareAsync(request, transparent: true), token) : null;
                var render = picture is null ? await EvaluatePreviewAsync(request, seek?.Token ?? token) : null;
                if (request.Generation != previewGeneration || token.IsCancellationRequested ||
                    seek?.IsCancellationRequested == true || playback && !player.IsPlaying && !priming)
                {
                    picture?.Dispose();
                    continue;
                }
                if (picture is null && !player.IsPlaying && dragDocument is null && scheduler.Pending is not null)
                {
                    continue;
                }
                PublishFrame(request, picture, render);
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
                activeScrubGeneration = null;
                seeking = null;
            }
        }
        seekHint.Stop();
        transport.RebuildingFrame = false;
        presenting = false;
    }

    private void PublishFrame(PreviewRequest request, SKPicture? picture, Action<SKCanvas>? render)
    {
        var offset = Document.Range.Start;
        double Time() => request.InteractiveSeek ? request.Slot.Seconds :
            Volatile.Read(ref priming) ? Volatile.Read(ref position) : player.PositionSeconds - offset;
        request.Sample?.Submit();
        if (picture is not null)
        {
            // Evaluate eligibility against the clock at submission, even if the UI ticker stalled during preparation.
            playbackFrames.Enqueue(request, picture, Time());
        }
        else
        {
            playbackFrames.Clear();
        }
        if (picture is null || request.Slot.Index == scheduler.Due)
        {
            SequenceEditor.FrameReady(request.Pipeline);
        }
        if (waitingForFirstFrame)
        {
            waitingForFirstFrame = false;
            transport.EmptyPreview = "";
        }
        var divisor = request.Profile?.Divisor ?? 1;
        transport.PreviewDivisor = divisor;
        transport.ShowingSimplified = request.Profile?.Simplified == true;
        transport.RebuildingFrame = false;
        seekHint.Stop();
        if (picture is not null && request.Adaptive)
        {
            scheduler.Observe(request, divisor, Stopwatch.GetElapsedTime(request.Requested).TotalSeconds);
        }
        // When capped, prefetch only queues frames. Invalidate on presentation deadlines to avoid redrawing at the display rate.
        if (picture is not null && scheduler.Limited && request.Generation == presentedGeneration &&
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
                if (render is null)
                {
                    playbackFrames.Draw(canvas, context, request.Generation, Time);
                }
                else
                {
                    request.Sample?.BeginDraw();
                    render(canvas);
                    request.Sample?.Complete(context, render, Time);
                }
            }
            catch (Exception error)
            {
                Dispatcher.UIThread.Post(() => ShowFrameError(request, error));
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
        transport.Status = error.Message;
        if (waitingForFirstFrame)
        {
            transport.EmptyPreview = error.Message;
        }
    }
}
