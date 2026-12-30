namespace NanoVideo.Media;

/// <summary>Project timeline analysis shares stereo playback PCM with an independent read handle per consumer.</summary>
public sealed class TimelineAnalysisStore(string projectDirectory)
{
    private readonly string directory = Path.GetFullPath(projectDirectory);
    private readonly AudioSourceCache cache = new(Path.Combine(projectDirectory, "caches", "audio"));

    public async Task<TimelineAudioSource> OpenAsync(string path, CancellationToken token = default)
    {
        var file = await cache.LoadPcmAsync(path, true, token).ConfigureAwait(false);
        return new TimelineAudioSource(file, Path.Combine(directory, "caches", "timeline-audio"));
    }

    /// <summary>Prefer the digest confirmed by the preview snapshot. Recheck file content on a cache miss.</summary>
    public async Task<TimelineAudioSource> OpenAsync(string path, string contentHash, CancellationToken token = default)
    {
        var file = await cache.LoadStereoAsync(path, contentHash, token).ConfigureAwait(false);
        return new TimelineAudioSource(file, Path.Combine(directory, "caches", "timeline-audio"));
    }
}
