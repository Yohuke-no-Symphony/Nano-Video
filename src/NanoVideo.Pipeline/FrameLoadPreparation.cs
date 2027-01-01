using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

// One root load in an offline worker. Child compositions inherit the compiled scripts and normal loading order.
internal sealed class FrameLoadPreparation
{
    private long previous = Stopwatch.GetTimestamp();
    private Task<VideoSource>? videoProbe;
    private Task<MusicSignals>? music;
    private Guid? firstVideo;
    private Task<ProjectScripts>? scripts;

    internal void StartScripts(Func<CancellationToken, ProjectScripts> compile, CancellationToken token)
    {
        // Compilation and validation use only immutable inputs from the authorized snapshot.
        scripts = Task.Run(() =>
        {
            var started = Stopwatch.GetTimestamp();
            var result = compile(token);
            ScriptMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return result;
        }, token);
    }

    internal Task<ProjectScripts>? Scripts => scripts;

    internal void StartMusic(Func<CancellationToken, Task<MusicSignals>> load, CancellationToken token)
    {
        music = Task.Run(async () =>
        {
            var start = Stopwatch.GetTimestamp();
            var result = await load(token).ConfigureAwait(false);
            MusicMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return result;
        }, token);
    }

    internal async Task<MusicSignals> TakeMusicAsync()
    {
        var start = Stopwatch.GetTimestamp();
        var result = await music!.ConfigureAwait(false);
        music = null;
        MusicWaitMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return result;
    }

    internal void ProbeFirstVideo(ProjectFile file, HashSet<Guid> referenced, HardwareMode mode, CancellationToken token)
    {
        firstVideo = FirstVideo(file.Document);
        if (firstVideo is not { } id || !referenced.Contains(id) ||
            file.Document.Assets.FirstOrDefault(a => a.Id == id) is not { Kind: AssetKind.Video } asset)
        {
            return;
        }
        var path = AssetCatalog.ResolvePlayback(file, asset);
        if (File.Exists(path))
        {
            videoProbe = Task.Run(async () =>
            {
                var started = Stopwatch.GetTimestamp();
                var result = await VideoSource.OpenAsync(path, token, mode: mode).ConfigureAwait(false);
                ProbeMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return result;
            }, token);
        }
    }

    internal Task<VideoSource>? TakeProbe(Guid id)
    {
        if (id != firstVideo)
        {
            return null;
        }
        var probe = videoProbe;
        videoProbe = null;
        return probe is null ? null : FinishProbeAsync(probe);
    }

    private async Task<VideoSource> FinishProbeAsync(Task<VideoSource> probe)
    {
        var started = Stopwatch.GetTimestamp();
        var result = await probe.ConfigureAwait(false);
        ProbeWaitMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return result;
    }

    internal async Task DrainAsync()
    {
        if (music is not null)
        {
            await ((Task)music).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (music.IsCompletedSuccessfully)
            {
                music.Result.Dispose();
            }
        }
        if (scripts is not null)
        {
            await ((Task)scripts).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        if (videoProbe is not null)
        {
            await ((Task)videoProbe).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (videoProbe.IsCompletedSuccessfully)
            {
                videoProbe.Result.Dispose();
            }
        }
    }

    internal static Guid? FirstVideo(ProjectDocument document)
    {
        // Metadata and the color table do not depend on speed, trim points or pixel positions.
        var start = document.Range.Start;
        return document.Sequence.Tracks.Where(t => t.ParentId is null && t.Visible)
            .SelectMany(t => t.Clips)
            .FirstOrDefault(c => c is { Kind: ClipKind.Video, ContentDisabled: false, AssetId: not null } &&
                c.Start <= start && c.End > start)?.AssetId;
    }

    public double GraphMs { get; private set; }
    public double MusicMs { get; private set; }
    public double MusicWaitMs { get; private set; }
    public double ProbeMs { get; private set; }
    public double ProbeWaitMs { get; private set; }
    public double ScriptMs { get; private set; }
    public double ScriptWaitMs { get; private set; }
    public bool? ScriptCacheHit { get; private set; }
    public double BindingsMs { get; private set; }
    public double ImagesMs { get; private set; }
    public double AssetsMs { get; private set; }
    public double AudioMixMs { get; private set; }
    public double AnalysisMs { get; private set; }
    public double CompositionsMs { get; private set; }

    internal void GraphReady() => GraphMs = Split();

    internal void ScriptReady(bool? cacheHit)
    {
        ScriptWaitMs = Split();
        ScriptCacheHit = cacheHit;
        scripts = null;
    }

    internal void BindingsReady() => BindingsMs = Split();
    internal void AssetsReady() => AssetsMs = Split();
    internal async Task PrepareAssetsAsync(Func<CancellationToken, Task> images, Func<CancellationToken, Task> sources,
        CancellationToken token)
    {
        (ImagesMs, _) = await RunPairAsync(images, sources, token).ConfigureAwait(false);
    }

    internal async Task PrepareAudioAsync(Func<CancellationToken, Task> mix, Func<CancellationToken, Task> analyze,
        CancellationToken token)
    {
        (AudioMixMs, AnalysisMs) = await RunPairAsync(mix, analyze, token).ConfigureAwait(false);
        previous = Stopwatch.GetTimestamp();
    }

    private static async Task<(double, double)> RunPairAsync(Func<CancellationToken, Task> background,
        Func<CancellationToken, Task> foreground, CancellationToken token)
    {
        // Each operation owns its output. Drain both before disposing partially loaded resources.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var first = Task.Run(() => MeasureAsync(background), stop.Token);
        var second = MeasureAsync(foreground);
        await Task.WhenAll(first, second).ConfigureAwait(false);
        return (first.Result, second.Result);

        async Task<double> MeasureAsync(Func<CancellationToken, Task> prepare)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await prepare(stop.Token).ConfigureAwait(false);
                return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    internal void CompositionsReady() => CompositionsMs = Split();

    private double Split()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
        previous = now;
        return elapsed;
    }
}
