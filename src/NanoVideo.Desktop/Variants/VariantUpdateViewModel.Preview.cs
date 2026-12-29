using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed partial class VariantUpdateViewModel
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private CancellationTokenSource? rendering;
    private DesignPreview? before;
    private DesignPreview? after;
    private CompositionUpdate? loaded;
    private VariantTarget artwork = null!;
    private double seconds;
    private bool started;
    private bool closed;

    internal Task PreviewReady { get; private set; } = Task.CompletedTask;
    public Bitmap? Before { get; private set; }
    public Bitmap? After { get; private set; }
    public string Message { get; private set; } = "";
    public bool HasMessage => Message.Length != 0;
    public long LastFrame { get; private set; }
    public long Frame
    {
        get => FrameAt(seconds, SelectedRate);
        set
        {
            var index = Math.Clamp(value, 0, LastFrame);
            if (index != Frame)
            {
                seconds = TimeAt(index, SelectedRate);
                NotifyTime();
                RequestPreview();
            }
        }
    }
    public string Stamp => $"{UiLanguage.Format("VariantFrame", Frame)}   {TimeSpan.FromSeconds(seconds):hh\\:mm\\:ss\\.fff}";
    private FrameRate SelectedRate { get; set; } = null!;
    public VariantTarget Artwork
    {
        get => artwork;
        set
        {
            if (value is not null && SetProperty(ref artwork, value))
            {
                SetTimeline();
                RequestPreview();
            }
        }
    }

    [RelayCommand]
    private void Previous() => Frame--;

    [RelayCommand]
    private void Next() => Frame++;

    internal void StartPreview()
    {
        if (!started)
        {
            started = true;
            RequestPreview();
        }
    }

    private static long FrameAt(double time, FrameRate rate) =>
        (long)Math.Floor(Math.BitIncrement(time * rate.Numerator / rate.Denominator));

    private static double TimeAt(long index, FrameRate rate) => index * (double)rate.Denominator / rate.Numerator;

    private void SetTimeline()
    {
        var timeline = update.Preview.Timelines.Single(item => item.Id == artwork.Id);
        var current = artwork.Id == update.VariantId ? update.Current : timeline;
        SelectedRate = current.FrameRate;
        var end = current.Range.End ?? current.Sequence.Tracks.SelectMany(track => track.Clips)
            .Select(clip => clip.End).DefaultIfEmpty().Max();
        SetDuration(end - current.Range.Start);
    }

    private void SetDuration(double duration)
    {
        var limit = Math.Max(0, (long)Math.Ceiling(duration * SelectedRate.Numerator / SelectedRate.Denominator) - 1);
        if (LastFrame != limit)
        {
            LastFrame = limit;
            OnPropertyChanged(nameof(LastFrame));
        }
        seconds = TimeAt(Math.Clamp(Frame, 0, LastFrame), SelectedRate);
        NotifyTime();
    }

    private void NotifyTime()
    {
        OnPropertyChanged(nameof(Frame));
        OnPropertyChanged(nameof(Stamp));
    }

    private void RequestPreview()
    {
        if (!started || closed)
        {
            return;
        }
        rendering?.Cancel();
        var request = new CancellationTokenSource();
        rendering = request;
        Message = UiLanguage.Get("LoadingPreview");
        NotifyMessage();
        PreviewReady = RefreshAsync(update, artwork.Id, seconds, request);
    }

    private async Task RefreshAsync(CompositionUpdate selected, Guid id, double time, CancellationTokenSource request)
    {
        var token = request.Token;
        Bitmap? left = null;
        Bitmap? right = null;
        try
        {
            await gate.WaitAsync(token);
            try
            {
                var duration = await Task.Run(async () =>
                {
                    if (before?.TimelineId != id)
                    {
                        before?.Dispose();
                        before = null;
                        before = await DesignPreview.OpenAsync(file, id, trusted, token);
                    }
                    if (after?.TimelineId != id || loaded != selected)
                    {
                        after?.Dispose();
                        after = null;
                        after = await DesignPreview.OpenAsync(file with { Document = selected.Preview }, id, trusted, token);
                        loaded = selected;
                    }
                    var limit = Math.Min(before.Duration, after.Duration);
                    var last = Math.Max(0, (long)Math.Ceiling(limit * before.Rate.Numerator / before.Rate.Denominator) - 1);
                    var at = Math.Min(time, TimeAt(last, before.Rate));
                    left = await before.DrawAsync(at, token);
                    right = await after.DrawAsync(at, token);
                    return limit;
                }, token);
                token.ThrowIfCancellationRequested();
                SetDuration(duration);
                SetImages(left, right);
                left = right = null;
                Message = "";
                NotifyMessage();
            }
            finally
            {
                gate.Release();
            }
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
            {
                SetImages(null, null);
                Message = error.Message;
                NotifyMessage();
            }
        }
        finally
        {
            left?.Dispose();
            right?.Dispose();
            if (rendering == request)
            {
                rendering = null;
            }
            request.Dispose();
        }
    }

    private void NotifyMessage()
    {
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasMessage));
    }

    private void SetImages(Bitmap? left, Bitmap? right)
    {
        var oldLeft = Before;
        var oldRight = After;
        Before = left;
        After = right;
        OnPropertyChanged(nameof(Before));
        OnPropertyChanged(nameof(After));
        oldLeft?.Dispose();
        oldRight?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (closed)
        {
            return;
        }
        closed = true;
        rendering?.Cancel();
        await gate.WaitAsync();
        try
        {
            SetImages(null, null);
            before?.Dispose();
            after?.Dispose();
        }
        finally
        {
            gate.Dispose();
        }
    }
}
