using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Media;
using NanoVideo.Pipeline;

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
    private readonly string projectDirectory;
    private AudioMix? audition;
    private int disposed;

    private SourcePlayer(ProjectFile file, ProjectAsset asset, string path, VideoTime duration,
        VideoSource? video = null, VideoFrame? image = null, EventScore? score = null)
    {
        this.path = path;
        this.video = video;
        if (video is not null)
        {
            proxies.Attach(video, file.CacheProjectDirectory, path, asset.ImportSettings);
        }
        this.image = image;
        rate = file.Document.FrameRate;
        projectDirectory = file.CacheProjectDirectory;
        analysis = new(projectDirectory, asset.ImportSettings);
        Asset = asset;
        DurationSeconds = duration;
        Performance = score == null ? null : new(asset, score);
    }

    public ProjectAsset Asset { get; }
    public VideoTime DurationSeconds { get; }
    public int Width => video?.Width ?? image?.Width ?? 0;
    public int Height => video?.Height ?? image?.Height ?? 0;
    public bool HasAudio => Asset.Kind == AssetKind.Audio || video is { HasAudio: true } && Asset.ImportSettings?.VideoAudio != false;
    public VideoTime AudioOffsetSeconds => video?.Info.AudioOffsetSeconds ?? 0;
    internal ScorePerformance? Performance { get; }
    public EventScore? Score => Performance?.Score;
    public VideoTime PositionSeconds => playback.PositionSeconds;
    public bool IsPlaying => playback.IsPlaying;
    public string? Error => playback.Error;

    public static async Task<SourcePlayer> OpenAsync(ProjectFile file, ProjectAsset asset, HardwareMode mode,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = AssetCatalog.ResolvePlayback(file, asset);
        switch (asset.Kind)
        {
            case AssetKind.Video:
                var video = await VideoSource.OpenAsync(path, token, mode: mode).ConfigureAwait(false);
                return new(file, asset, path, video.DurationSeconds, video: video);
            case AssetKind.Image:
                using (var image = await ImportedImage.OpenAsync(file.CacheProjectDirectory, path, asset.ImportSettings ?? new(), token)
                    .ConfigureAwait(false))
                {
                    token.ThrowIfCancellationRequested();
                    return new(file, asset, path, 5, image: image.Frame());
                }
            case AssetKind.Audio:
                var info = await MediaProbe.ReadAsync(path, token).ConfigureAwait(false);
                if (!info.HasAudio)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("MediaClipAudioMissing", asset.Name));
                }
                return new(file, asset, path, info.DurationSeconds);
            case AssetKind.Midi:
                var score = await MediaImporter.OpenScoreAsync(file.CacheProjectDirectory, asset, path, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new(file, asset, path, score.DurationSeconds, score: score);
            default:
                throw new ArgumentOutOfRangeException(nameof(asset));
        }
    }

    public async Task<VideoFrame?> GetFrameAsync(VideoTime seconds, CancellationToken token, PreviewRender? preview = null)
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

    public Task<VideoTime> StepAsync(VideoTime seconds, int direction, CancellationToken token)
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
        return Task.FromResult(VideoTime.Clamp(position, 0, DurationSeconds));
    }

    public async Task PlayAsync(VideoTime start, VideoTime end, bool muted, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        token.ThrowIfCancellationRequested();
        end = Math.Clamp(end, 0, DurationSeconds);
        start = Math.Clamp(start, 0, end);
        if (!HasAudio || muted)
        {
            playback.Play(AudioMix.Silent, start, end);
        }
        else if (Asset.ImportSettings is not { Preload: false, ProcessesAudio: false })
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            var mix = audition ?? await AudioMix.AuditionAsync(projectDirectory, Asset, path, DurationSeconds,
                AudioOffsetSeconds, stop.Token);
            if (stop.IsCancellationRequested || disposed != 0)
            {
                if (audition != mix)
                {
                    mix.Dispose();
                }
                stop.Token.ThrowIfCancellationRequested();
                throw new ObjectDisposedException(nameof(SourcePlayer));
            }
            if (audition is not null && audition != mix)
            {
                mix.Dispose();
            }
            audition ??= mix;
            playback.Play(audition, start, end);
        }
        else
        {
            playback.Play(path, start, end, AudioOffsetSeconds);
        }
    }

    public void Pause() => playback.Pause();

    public void Seek(VideoTime seconds)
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
        audition?.Dispose();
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
}
