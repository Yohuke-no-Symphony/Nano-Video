using System.Threading.Channels;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Assets;

internal sealed class InspectorScenePlayback : ObservableObject, IInspectorPlayback, IDisposable
{
    private readonly InspectorScene scene;
    private readonly Func<ProjectFile, CancellationToken, Task<FramePipeline>> load;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Channel<long> requests = Channel.CreateBounded<long>(new BoundedChannelOptions(1)
    {
        SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest
    });
    private readonly DispatcherTimer timer = new();
    private AudioPlayer? player;
    private AudioMix mix = AudioMix.Silent;
    private long requested = -1;
    private double position;
    private double offset;
    private bool disposed;

    internal InspectorScenePlayback(InspectorScene scene, Func<ProjectFile, CancellationToken, Task<FramePipeline>> load)
    {
        this.scene = scene;
        this.load = load;
        timer.Interval = TimeSpan.FromSeconds((double)scene.Rate.Denominator / scene.Rate.Numerator);
        timer.Tick += Tick;
    }

    public double Duration { get; private set; }
    public bool CanPlay => !disposed && Duration > 0;
    public bool IsPlaying => timer.IsEnabled;
    public double Position
    {
        get => position;
        set
        {
            if (CanPlay && double.IsFinite(value) && SetProperty(ref position, Math.Clamp(value, 0, Duration)))
            {
                Request();
            }
        }
    }

    internal event Action<SKBitmap>? Presented;
    internal event Action<string>? Status;
    internal Task Completion { get; private set; } = Task.CompletedTask;

    internal void Start(double initial)
    {
        Completion = RenderAsync(initial, lifetime.Token);
    }

    private async Task RenderAsync(double initial, CancellationToken token)
    {
        try
        {
            var values = scene.IsLogic ? scene.CompileValues() : null;
            var snapshot = values is null ? scene.Snapshot() : null;
            using var pipeline = snapshot is null ? null : await Task.Run(() => load(snapshot, token), token);
            token.ThrowIfCancellationRequested();
            using var audio = new AudioPlayer();
            player = audio;
            mix = pipeline?.Mix ?? AudioMix.Silent;
            offset = snapshot?.Document.Range.Start.TotalSeconds ?? 0;
            Duration = pipeline?.Duration.TotalSeconds ?? InspectorScene.SAMPLE_DURATION;
            if (Duration <= 0)
            {
                throw new InvalidDataException(UiLanguage.Get("InspectorPreview.NoOutput"));
            }
            OnPropertyChanged(nameof(Duration));
            OnPropertyChanged(nameof(CanPlay));
            Position = initial;
            Request();
            var divisor = pipeline?.Size.Width switch { > 1280 => 4, > 640 => 2, _ => 1 };
            using var bitmap = pipeline is null ? null : new SKBitmap((pipeline.Size.Width + divisor - 1) / divisor,
                (pipeline.Size.Height + divisor - 1) / divisor, SKColorType.Bgra8888, SKAlphaType.Premul);
            await foreach (var frame in requests.Reader.ReadAllAsync(token))
            {
                token.ThrowIfCancellationRequested();
                if (values is not null)
                {
                    Status?.Invoke(values(frame, token));
                    continue;
                }
                // One evaluation at a time per pipeline. Publish intermediate frames only during playback.
                await Task.Run(async () =>
                {
                    var draw = await pipeline!.EvaluatePreviewAsync(new(frame, scene.Rate), token, new(divisor));
                    token.ThrowIfCancellationRequested();
                    using var canvas = new SKCanvas(bitmap!);
                    canvas.Clear(SKColors.Transparent);
                    canvas.Scale((float)bitmap!.Width / pipeline.Size.Width, (float)bitmap.Height / pipeline.Size.Height);
                    draw(canvas);
                }, token);
                if (!disposed && (IsPlaying || requested == frame))
                {
                    Presented?.Invoke(bitmap!);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!disposed)
            {
                timer.Stop();
                OnPropertyChanged(nameof(IsPlaying));
                Duration = 0;
                OnPropertyChanged(nameof(CanPlay));
                Status?.Invoke(ex.Message);
            }
        }
        finally
        {
            mix = AudioMix.Silent;
            player = null;
        }
    }

    private void Request()
    {
        var frame = scene.Rate.FrameAt(Position, 0, Duration);
        if (frame != requested)
        {
            requested = frame;
            requests.Writer.TryWrite(frame);
        }
    }

    public void TogglePlayback()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else if (CanPlay && player is not null)
        {
            if (Position >= Duration)
            {
                Position = 0;
            }
            player.Play(mix, Position + offset, Duration + offset);
            timer.Start();
            OnPropertyChanged(nameof(IsPlaying));
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (player is null)
        {
            return;
        }
        Position = player.PositionSeconds - offset;
        if (!player.IsPlaying || Position >= Duration)
        {
            Pause();
            if (player.Error is { Length: > 0 } error)
            {
                Status?.Invoke(error);
            }
        }
    }

    public void Pause()
    {
        if (IsPlaying)
        {
            timer.Stop();
            player?.Pause();
            OnPropertyChanged(nameof(IsPlaying));
        }
    }

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            Pause();
            timer.Tick -= Tick;
            requests.Writer.TryComplete();
            lifetime.Cancel();
            lifetime.Dispose();
        }
    }
}
