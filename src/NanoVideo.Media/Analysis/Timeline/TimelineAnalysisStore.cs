using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Project timeline analysis shares stereo playback PCM with an independent read handle per consumer.</summary>
public sealed class TimelineAnalysisStore(string projectDirectory, MediaImportSettings? settings = null)
{
    private readonly string directory = Path.GetFullPath(projectDirectory);
    private readonly AudioSourceCache cache = new(ProjectCache.Resolve(projectDirectory, ProjectCache.AUDIO));

    public async Task<TimelineAudioSource> OpenAsync(string path, CancellationToken token = default)
    {
        var file = await cache.LoadPcmAsync(path, true, token, settings).ConfigureAwait(false);
        return new TimelineAudioSource(file, ProjectCache.Resolve(directory, ProjectCache.TIMELINE_AUDIO));
    }

    /// <summary>Prefer the digest confirmed by the preview snapshot. Recheck file content on a cache miss.</summary>
    public async Task<TimelineAudioSource> OpenAsync(string path, string contentHash, CancellationToken token = default)
    {
        var file = await cache.LoadStereoAsync(path, contentHash, token, settings).ConfigureAwait(false);
        return new TimelineAudioSource(file, ProjectCache.Resolve(directory, ProjectCache.TIMELINE_AUDIO));
    }
}
