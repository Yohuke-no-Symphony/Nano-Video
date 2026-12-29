using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourcePreviewViewModel
{
    private bool haveStill;
    private bool playSelection;

    public void Seek(double time)
    {
        if (Player is not { } current || !double.IsFinite(time))
        {
            return;
        }
        ++stepRequest;
        Pause();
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
            if (!token.IsCancellationRequested)
            {
                Error = ex.Message;
            }
        }
    }

    public async Task PlayAsync(bool selectionOnly = false)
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
        Starting?.Invoke();
        var start = selectionOnly ? range.In : Position >= Duration ? 0 : Position;
        var end = selectionOnly ? range.Out : Duration;
        playSelection = selectionOnly;
        Error = "";
        var token = session.Token;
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
                Error = ex.Message;
            }
        }
    }

    partial void OnMutedChanged(bool value)
    {
        if (Playing && Player is { } source && session is { } lifetime)
        {
            var end = playSelection ? Selection!.Out : Duration;
            _ = ResumeAsync(source, end, lifetime.Token);
        }
    }

    private async Task ResumeAsync(SourcePlayer source, double end, CancellationToken token)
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
                Error = ex.Message;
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
                Error = error;
            }
        }
        Present(source.PositionSeconds);
    }

    private void Present(double time)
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

    // 拖动时合并请求，永远只保留当前素材的最后一次定位。播放中允许完成的帧按顺序显示。
    private async Task RenderAsync(SourcePlayer source, CancellationToken token)
    {
        try
        {
            int number;
            do
            {
                number = requested;
                var frame = await source.GetFrameAsync(Position, token);
                if (token.IsCancellationRequested)
                {
                    return;
                }
                if (frame is not null && (number == requested || Playing))
                {
                    FrameReady?.Invoke(frame);
                    haveStill = source.Asset.Kind == AssetKind.Image;
                }
            }
            while (number != requested && !haveStill);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                Error = ex.Message;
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
        opening = null;
        stateFile = null;
        Player = null;
        Position = VisibleStart = VisibleEnd = 0;
        currentRange = null;
        Unavailable = null;
        Active = null;
        Subclips = [];
        Error = "";
        Loading = haveStill = false;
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
