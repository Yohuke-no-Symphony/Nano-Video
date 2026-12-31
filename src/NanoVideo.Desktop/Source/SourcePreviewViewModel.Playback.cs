using System.Diagnostics;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourcePreviewViewModel
{
    private bool haveStill;
    private bool playSelection;
    private bool scrubbing;
    private string? renderError;
    private readonly AdaptivePreview adaptive = new();
    private PreviewQuality quality = PreviewQuality.Full;

    internal PreviewQuality Quality
    {
        get => quality;
        set
        {
            if (quality != value)
            {
                quality = value;
                adaptive.Reset();
                RefreshResolution();
            }
        }
    }

    partial void OnScaleChanged(double value) => RefreshResolution();

    private void RefreshResolution()
    {
        if (IsVideo && (Playing || scrubbing))
        {
            Present(Position);
        }
    }

    public void Seek(VideoTime time) => Seek(time, false);

    internal void Scrub(VideoTime time) => Seek(time, true);

    internal void EndScrub()
    {
        if (scrubbing)
        {
            scrubbing = false;
            if (IsVideo)
            {
                Present(Position);
            }
        }
    }

    private void Seek(VideoTime time, bool dragging)
    {
        if (Player is not { } current || !double.IsFinite(time))
        {
            return;
        }
        ++stepRequest;
        Pause();
        scrubbing = dragging;
        var next = Boundary(time);
        current.Seek(next);
        Present(next);
    }

    public async Task StepAsync(int direction)
    {
        if (Player is not { } current || session is null)
        {
            return;
        }
        Pause();
        var id = ++stepRequest;
        var token = session.Token;
        try
        {
            var next = await current.StepAsync(Position, direction, token);
            if (!token.IsCancellationRequested && stepRequest == id)
            {
                Seek(next);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested && stepRequest == id)
            {
                ReportFailure(current.Asset, ex.Message, ex.StackTrace);
            }
        }
    }

    public Task PlayAsync(bool selectionOnly = false) => PlayCoreAsync(selectionOnly, default);

    internal async Task PlayCoreAsync(bool selectionOnly, CancellationToken cancellationToken)
    {
        if (Player is not { } current || session is null || Selection is not { } range)
        {
            return;
        }
        ++stepRequest;
        if (Playing)
        {
            Pause();
            if (!selectionOnly)
            {
                return;
            }
        }
        scrubbing = false;
        Starting?.Invoke();
        VideoTime start = selectionOnly ? range.In : Position >= Duration ? 0 : Position;
        VideoTime end = selectionOnly ? range.Out : Duration;
        playSelection = selectionOnly;
        Error = "";
        using var request = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(session.Token, cancellationToken) : null;
        var token = request?.Token ?? session.Token;
        try
        {
            await current.PlayAsync(start, end, Muted, token);
            if (!token.IsCancellationRequested)
            {
                Playing = true;
                Present(start);
                timer.Start();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                ReportFailure(current.Asset, ex.Message, ex.StackTrace);
            }
        }
    }

    partial void OnMutedChanged(bool value)
    {
        if (Playing && Player is { } source && session is { } lifetime)
        {
            VideoTime end = playSelection ? Selection!.Out : Duration;
            _ = ResumeAsync(source, end, lifetime.Token);
        }
    }

    private async Task ResumeAsync(SourcePlayer source, VideoTime end, CancellationToken token)
    {
        try
        {
            await source.PlayAsync(source.PositionSeconds, end, Muted, token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                Pause();
                ReportFailure(source.Asset, ex.Message, ex.StackTrace);
            }
        }
    }

    public void Pause()
    {
        timer.Stop();
        if (Player is { } source && Playing)
        {
            source.Pause();
            Playing = false;
            Present(source.PositionSeconds);
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (Player is not { } source)
        {
            return;
        }
        if (!source.IsPlaying)
        {
            timer.Stop();
            Playing = false;
            if (source.Error is { } error)
            {
                ReportFailure(source.Asset, error);
            }
        }
        Present(source.PositionSeconds);
    }

    private void Present(VideoTime time)
    {
        Position = Math.Clamp(time, 0, Duration);
        OnPropertyChanged(nameof(CurrentTime));
        PlayheadChanged?.Invoke();
        if (!HasPicture || haveStill || session is null)
        {
            return;
        }
        ++requested;
        if (rendering is null || rendering.IsCompleted)
        {
            rendering = RenderAsync(Player!, session.Token);
        }
    }

    // During scrubbing keep only the last seek for the current asset. During playback present completed frames in order.
    private async Task RenderAsync(SourcePlayer source, CancellationToken token)
    {
        try
        {
            int number;
            do
            {
                number = requested;
                var start = Stopwatch.GetTimestamp();
                // Keep source pixels for zooming and frame stepping. Fit mode may reuse reduced frames from the same PTS interval.
                var divisor = adaptive.Select(quality, Playing, scrubbing, (Playing || scrubbing) && Scale == 0 && IsVideo);
                var frame = await source.GetFrameAsync(Position, token, divisor > 1 ? new PreviewRender(divisor) : null);
                if (token.IsCancellationRequested)
                {
                    return;
                }
                if (frame is not null && (number == requested || Playing &&
                    divisor == adaptive.Select(quality, true, false, Scale == 0 && IsVideo)))
                {
                    FrameReady?.Invoke(frame);
                    renderError = null;
                    if (Playing && IsVideo && Scale == 0 && quality == PreviewQuality.Auto)
                    {
                        adaptive.Observe(divisor, Stopwatch.GetElapsedTime(start).TotalSeconds, timer.Interval.TotalSeconds);
                    }
                    haveStill = source.Asset.Kind == AssetKind.Image;
                }
            }
            while (number != requested && !haveStill);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                if (renderError != ex.Message)
                {
                    renderError = ex.Message;
                    ReportFailure(source.Asset, ex.Message, ex.StackTrace);
                }
                Pause();
            }
        }
    }

    public void Save()
    {
        if (currentRange is { } selection && stateFile is { } path)
        {
            new SourceViewState(selection, Position, VisibleStart, VisibleEnd, Spectrum, Scale).Save(path);
        }
    }

    public void Clear()
    {
        ++stepRequest;
        Pause();
        Save();
        var old = Player;
        session?.Cancel();
        session?.Dispose();
        session = null;
        rendering = null;
        renderError = null;
        opening = null;
        stateFile = null;
        Player = null;
        Position = VisibleStart = VisibleEnd = 0;
        currentRange = null;
        Unavailable = null;
        Active = null;
        Subclips = [];
        Error = "";
        Loading = haveStill = scrubbing = false;
        adaptive.Reset();
        FrameReady?.Invoke(null);
        RefreshSource();
        old?.Dispose();
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        timer.Tick -= Tick;
        UiLanguage.Changed -= RefreshText;
        Clear();
    }
}
