namespace NanoVideo.Media;

/// <summary>工程级时间轴分析，共用播放所需的双声道 PCM，每个使用方单独持有读取句柄。</summary>
public sealed class TimelineAnalysisStore(string projectDirectory)
{
    private readonly string directory = Path.GetFullPath(projectDirectory);
    private readonly AudioSourceCache cache = new(Path.Combine(projectDirectory, "caches", "audio"));

    public async Task<TimelineAudioSource> OpenAsync(string path, CancellationToken token = default)
    {
        var file = await cache.LoadPcmAsync(path, true, token).ConfigureAwait(false);
        return new TimelineAudioSource(file, Path.Combine(directory, "caches", "timeline-audio"));
    }

    /// <summary>优先使用当前预览快照已确认的源摘要，缓存缺失时重新校验文件内容。</summary>
    public async Task<TimelineAudioSource> OpenAsync(string path, string contentHash, CancellationToken token = default)
    {
        var file = await cache.LoadStereoAsync(path, contentHash, token).ConfigureAwait(false);
        return new TimelineAudioSource(file, Path.Combine(directory, "caches", "timeline-audio"));
    }
}
