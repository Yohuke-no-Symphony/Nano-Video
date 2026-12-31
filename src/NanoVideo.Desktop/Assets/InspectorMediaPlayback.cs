using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed class InspectorMediaPlayback : ObservableObject, IInspectorPlayback, IDisposable
{
    private readonly SourcePreviewViewModel source;
    private CancellationTokenSource? starting;
    private bool disposed;

    internal InspectorMediaPlayback(SourcePreviewViewModel source)
    {
        this.source = source;
        source.PlayheadChanged += PositionChanged;
        source.PropertyChanged += SourceChanged;
    }

    public double Duration => source.Duration.TotalSeconds;
    public bool IsPlaying => !disposed && (starting is not null || source.Playing);
    public bool CanPlay => !disposed && source.HasSource && !source.IsImage;
    public double Position
    {
        get => source.Position.TotalSeconds;
        set
        {
            if (CanPlay && double.IsFinite(value) && value != Position)
            {
                Pause();
                source.Seek(value);
            }
        }
    }

    private void PositionChanged() => OnPropertyChanged(nameof(Position));

    private void SourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(source.Playing))
        {
            OnPropertyChanged(nameof(IsPlaying));
        }
    }

    public void TogglePlayback()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else if (CanPlay)
        {
            _ = StartAsync();
        }
    }

    private async Task StartAsync()
    {
        // A pause or seek can arrive while the audio mix is still being prepared.
        using var pending = starting = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsPlaying));
        try
        {
            await source.PlayCoreAsync(false, pending.Token);
        }
        finally
        {
            if (starting == pending)
            {
                starting = null;
                OnPropertyChanged(nameof(IsPlaying));
            }
        }
    }

    public void Pause()
    {
        if (starting is { } pending)
        {
            starting = null;
            pending.Cancel();
            OnPropertyChanged(nameof(IsPlaying));
        }
        source.Pause();
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        Pause();
        source.PlayheadChanged -= PositionChanged;
        source.PropertyChanged -= SourceChanged;
        OnPropertyChanged(nameof(CanPlay));
    }
}
