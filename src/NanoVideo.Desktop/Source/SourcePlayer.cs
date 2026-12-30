using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourcePlayer : IDisposable
{
    private readonly string path;
    private readonly FrameRate rate;
    private readonly VideoSource? video;
    private readonly PreviewVideoFrames proxies = new();
    private readonly VideoFrame? image;
    private readonly AudioPlayer playback = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly TimelineAnalysisStore analysis;
    private readonly SemaphoreSlim analysisGate = new(1, 1);
    private TimelineAudioSource? audio;
    private int disposed;

    private SourcePlayer(ProjectFile file, ProjectAsset asset, string path, double duration,
        VideoSource? video = null, VideoFrame? image = null, EventScore? score = null)
    {
        this.path = path;
        this.video = video;
        this.image = image;
        rate = file.Document.FrameRate;
        analysis = new(file.DirectoryPath);
        Asset = asset;
        DurationSeconds = duration;
        Performance = score == null ? null : new(asset, score);
    }

    public ProjectAsset Asset { get; }
    public double DurationSeconds { get; }
    public int Width => video?.Width ?? image?.Width ?? 0;
    public int Height => video?.Height ?? image?.Height ?? 0;
    public bool HasAudio => Asset.Kind == AssetKind.Audio || video is { HasAudio: true };
    public double AudioOffsetSeconds => video?.Info.AudioOffsetSeconds ?? 0;
    internal ScorePerformance? Performance { get; }
    public EventScore? Score => Performance?.Score;
    public double PositionSeconds => playback.PositionSeconds;
    public bool IsPlaying => playback.IsPlaying;
    public string? Error => playback.Error;

    public static async Task<SourcePlayer> OpenAsync(ProjectFile file, ProjectAsset asset, HardwareMode mode,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = AssetCatalog.Resolve(file, asset);
        switch (asset.Kind)
        {
            case AssetKind.Video:
                var video = await VideoSource.OpenAsync(path, token, mode: mode).ConfigureAwait(false);
                return new(file, asset, path, video.DurationSeconds, video: video);
            case AssetKind.Image:
                var image = await Task.Run(() => DecodeImage(path, asset.Name), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new(file, asset, path, 5, image: image);
            case AssetKind.Audio:
                var info = await MediaProbe.ReadAsync(path, token).ConfigureAwait(false);
                if (!info.HasAudio)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("MediaClipAudioMissing", asset.Name));
                }
                return new(file, asset, path, info.DurationSeconds);
            case AssetKind.Midi:
                var score = await EventScore.LoadAsync(path, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new(file, asset, path, score.DurationSeconds, score: score);
            default:
                throw new ArgumentOutOfRangeException(nameof(asset));
        }
    }

    public async Task<VideoFrame?> GetFrameAsync(double seconds, CancellationToken token, PreviewRender? preview = null)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        token.ThrowIfCancellationRequested();
        if (video == null)
        {
            return image;
        }
        var time = Math.Clamp(seconds, 0, Math.BitDecrement(DurationSeconds));
        return preview is { Divisor: > 1 }
            ? await proxies.ReadAsync(video, time, preview, token).ConfigureAwait(false)
            : await video.GetFrameAsync(time, token).ConfigureAwait(false);
    }

    public Task<double> StepAsync(double seconds, int direction, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        token.ThrowIfCancellationRequested();
        if (direction is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }
        var time = Math.Clamp(seconds, 0, DurationSeconds);
        if (video != null)
        {
            return video.StepAsync(time, direction, token);
        }
        var step = Asset.Kind == AssetKind.Audio
            ? 1d / AudioMix.SAMPLE_RATE
            : (double)rate.Denominator / rate.Numerator;
        var position = (Math.Round(time / step) + direction) * step;
        return Task.FromResult(Math.Clamp(position, 0, DurationSeconds));
    }

    public Task PlayAsync(double start, double end, bool muted, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        token.ThrowIfCancellationRequested();
        end = Math.Clamp(end, 0, DurationSeconds);
        start = Math.Clamp(start, 0, end);
        if (HasAudio && !muted)
        {
            playback.Play(path, start, end, AudioOffsetSeconds);
        }
        else
        {
            playback.Play(AudioMix.Silent, start, end);
        }
        return Task.CompletedTask;
    }

    public void Pause() => playback.Pause();

    public void Seek(double seconds)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        if (!playback.IsPlaying)
        {
            // The previous selection's out point must not restrict seeking after pause.
            playback.Stop();
        }
        playback.Seek(Math.Clamp(seconds, 0, DurationSeconds));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }
        lifetime.Cancel();
        playback.Dispose();
        video?.Dispose();
        proxies.Clear();
        analysisGate.Wait();
        try
        {
            audio?.Dispose();
            lifetime.Dispose();
        }
        finally
        {
            analysisGate.Release();
        }
    }

    private static VideoFrame DecodeImage(string path, string name)
    {
        using var codec = SKCodec.Create(path)
            ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineReadArtwork", name));
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var bitmap = SKBitmap.Decode(codec, info)
            ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineReadArtwork", name));
        return new(bitmap.Width, bitmap.Height, 0, bitmap.Bytes);
    }
}
