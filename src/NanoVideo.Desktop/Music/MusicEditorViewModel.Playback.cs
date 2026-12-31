using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Music;

internal sealed partial class MusicEditorViewModel
{
    private readonly AudioPlayer player = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / 60) };

    public event Action? ScopeChanged;
    public event Action? CursorChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlay))]
    private bool listen = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlay))]
    private bool click = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayIcon))]
    private bool playing;

    public bool CanPlay => CanEdit && (Listen && Preview?.PreviewPcm != null || Click && Beats.Points.Length > 0);
    public string PlayIcon => Playing ? "Pause" : "Play";
    public VideoTime Position { get; private set; }
    public string CursorText => TimelineRange.Format(Position);
    public bool OnBeat => Array.BinarySearch(Beats.Points, Position) >= 0;
    public VideoTime Duration => Range.Duration;
    public TimelineRange Range { get; private set; }

    partial void OnListenChanged(bool value) => Restart();
    partial void OnClickChanged(bool value) => Restart();

    [RelayCommand]
    public void Toggle()
    {
        if (Playing)
        {
            Stop();
        }
        else if (CanPlay)
        {
            if (Position >= Duration)
            {
                SetPosition(0);
            }
            var mix = new MusicAudition(Listen ? Preview?.PreviewPcm : null, Click ? Beats : null);
            player.Play(mix.Read, Position, Duration);
            Playing = true;
            timer.Start();
        }
    }

    private void Restart()
    {
        if (Playing)
        {
            Stop();
            Toggle();
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        SetPosition(player.PositionSeconds);
        if (!player.IsPlaying)
        {
            if (player.Error is { } error)
            {
                Report(error);
            }
            Stop();
        }
    }

    private void Stop()
    {
        timer.Stop();
        if (Playing)
        {
            player.Pause();
            SetPosition(player.PositionSeconds);
            Playing = false;
        }
        player.Stop();
    }

    public void Seek(VideoTime seconds)
    {
        Stop();
        SetPosition(Math.Clamp(seconds, 0, Duration));
    }

    private void SetPosition(VideoTime seconds)
    {
        Position = seconds;
        if (Playing && (seconds < Range.Start || seconds > Range.Start + Range.Span))
        {
            SetRange(Range.MoveTo(seconds));
        }
        CursorChanged?.Invoke();
        OnPropertyChanged(nameof(CursorText));
        OnPropertyChanged(nameof(OnBeat));
    }

    private void ResetScope(VideoTime duration, VideoTime seconds)
    {
        Range = new(duration, 0, duration);
        ScopeChanged?.Invoke();
        SetPosition(Math.Clamp(seconds, 0, duration));
    }

    public void SetRange(TimelineRange proposed)
    {
        var span = Math.Clamp(proposed.Span, Range.MinimumSpan, Duration);
        Range = new(Duration, Math.Clamp(proposed.Start, 0, Duration - span), span);
        ScopeChanged?.Invoke();
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        operation?.Cancel();
        operation = null;
        timer.Tick -= Tick;
        Stop();
        player.Dispose();
        Preview?.Dispose();
        Preview = null;
    }
}
