using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Editors;

internal sealed class ScriptPreviewSession : ObservableObject, IInspectorPlayback, IDisposable
{
    private readonly Guid instance = Guid.NewGuid();
    private readonly Guid assetId;
    private readonly Func<Task<AssetReader>> read;
    private readonly Func<bool> current;
    private readonly Action<ScriptLog> log;
    private readonly ScriptWorkerClient worker = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly LinkedList<EditorWindowEvent> pending = [];
    private readonly FrameRate frameRate;
    private readonly DispatcherTimer timer = new();
    private readonly Stopwatch clock = new();
    private AssetReader? assets;
    private double start;
    private double position;
    private double width;
    private double height;
    private double zoom;
    private long transportRevision;
    private bool busy;
    private bool disposed;

    internal ScriptPreviewSession(ProjectScripts build, Guid assetId, double position, FrameRate frameRate,
        Func<Task<AssetReader>> read, Func<bool> current, Action<ScriptLog> log)
    {
        this.assetId = assetId;
        this.position = position;
        this.frameRate = frameRate;
        this.read = read;
        this.current = current;
        this.log = log;
        worker.SetProject(build);
        timer.Interval = TimeSpan.FromSeconds((double)frameRate.Denominator / frameRate.Numerator);
        timer.Tick += Tick;
    }

    internal event Action<InspectorPreviewFrame, AssetReader>? Presented;
    internal event Action<Exception>? Failed;
    public double Duration { get; private set; }
    public bool IsPlaying => clock.IsRunning;
    public bool CanPlay => !disposed && Duration > 0;
    public double Position
    {
        get => position;
        set
        {
            if (CanPlay && double.IsFinite(value) && value != position)
            {
                SetPlayback(Math.Clamp(value, 0, Duration), false);
            }
        }
    }

    public void TogglePlayback()
    {
        if (CanPlay)
        {
            SetPlayback(position >= Duration ? 0 : position, !IsPlaying);
        }
    }

    public void Pause()
    {
        if (IsPlaying)
        {
            SetPlayback(position, false);
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        var next = start + clock.Elapsed.TotalSeconds;
        if (next >= Duration)
        {
            SetPlayback(Duration, false);
            return;
        }
        SetProperty(ref position, next, nameof(Position));
        Input(new());
    }

    private void SetPlayback(double next, bool playing)
    {
        if (disposed || position == next && IsPlaying == playing)
        {
            return;
        }
        transportRevision++;
        SetProperty(ref position, next, nameof(Position));
        if (playing)
        {
            start = next;
            clock.Restart();
            timer.Start();
        }
        else
        {
            timer.Stop();
            clock.Reset();
        }
        OnPropertyChanged(nameof(IsPlaying));
        Input(new());
    }

    internal void SetViewport(double width, double height, double zoom)
    {
        if (width > 0 && height > 0 && (this.width != width || this.height != height || this.zoom != zoom))
        {
            this.width = width;
            this.height = height;
            this.zoom = zoom;
            Input(new());
        }
    }

    internal void Input(EditorWindowEvent input)
    {
        if (disposed || height <= 0)
        {
            return;
        }
        // Coalesce refreshes and motion but preserve ordered press, release, key and cancellation events.
        if (pending.Last is { } last && (last.Value.Kind == "" ||
            input.Kind is "move" or "drag" && input.Kind == last.Value.Kind))
        {
            pending.RemoveLast();
        }
        pending.AddLast(input);
        if (!busy)
        {
            _ = PumpAsync();
        }
    }

    private async Task PumpAsync()
    {
        busy = true;
        var token = lifetime.Token;
        try
        {
            if (!Active())
            {
                return;
            }
            assets ??= await read().WaitAsync(token);
            while (pending.First is { } next && Active())
            {
                pending.RemoveFirst();
                var revision = transportRevision;
                var request = new InspectorPreviewRequest(instance, assetId, height, position, IsPlaying, next.Value)
                {
                    Width = width, Zoom = zoom, FrameRate = frameRate
                };
                var result = await worker.DrawPreviewAsync(request, assets, TimeSpan.FromSeconds(5), true, token, log);
                if (!Active())
                {
                    return;
                }
                if (!result.Success || result.Preview is not { } frame)
                {
                    throw new InvalidDataException(result.Diagnostics.FirstOrDefault()?.Message ??
                        UiLanguage.Get("InspectorResultInvalid"));
                }
                if (revision != transportRevision)
                {
                    continue;
                }
                Presented?.Invoke(frame, assets);
                if (Duration != frame.Duration)
                {
                    Duration = frame.Duration;
                    OnPropertyChanged(nameof(Duration));
                    OnPropertyChanged(nameof(CanPlay));
                }
                // Do not rewind a running clock to the request time when a slow frame arrives.
                var target = Math.Min(frame.Seek ?? position, Duration);
                SetPlayback(target, target < Duration && (frame.Playing ?? IsPlaying));
            }
        }
        catch (Exception error)
        {
            if (Active())
            {
                Dispose();
                Failed?.Invoke(error);
            }
        }
        finally
        {
            busy = false;
        }
    }

    private bool Active()
    {
        if (!disposed && !current())
        {
            Dispose();
        }
        return !disposed;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        timer.Stop();
        timer.Tick -= Tick;
        clock.Reset();
        pending.Clear();
        lifetime.Cancel();
        lifetime.Dispose();
        _ = worker.DisposeAsync();
        assets = null;
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(CanPlay));
    }
}
