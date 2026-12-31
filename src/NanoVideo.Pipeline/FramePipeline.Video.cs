using System.Diagnostics;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private async Task<VideoFrameStorage> ReadFrameAsync(Guid id, VideoSource video, double seconds, CancellationToken token,
        bool allowScale = true, double? next = null)
    {
        var previous = video.Backend;
        var profile = renderRequest.Value;
        var started = profile is null ? 0 : Stopwatch.GetTimestamp();
        VideoFrameStorage frame;
        if (allowScale && profile is { Divisor: > 1, Exact: false } request)
        {
            frame = new(await proxies.ReadAsync(video, seconds, request, token).ConfigureAwait(false));
        }
        else if (previewRecording.Value is { VideoLease: { } lease } preview)
        {
            frame = preview.Seek is { } seek
                ? await seek.Frames.AcquireOriginalAsync(video, seconds, profile, token).ConfigureAwait(false)
                : await video.AcquireFrameAsync(seconds, token).ConfigureAwait(false);
            lease.Hold(frame);
        }
        else
        {
            // Deferred drawing has no fixed release time. Treat its result as a public snapshot.
            frame = new(await video.GetFrameAsync(seconds, token).ConfigureAwait(false));
        }
        if (profile is not null)
        {
            profile.Video += Stopwatch.GetElapsedTime(started);
            profile.Decoder = video.Backend;
        }
        if (previewRecording.Value is { Seek: null } recording && profile is not { Divisor: > 1 })
        {
            if (recording.NextSeconds.HasValue)
            {
                recording.TrackVideo(video, next);
            }
            else
            {
                _ = ReadAheadAsync(video, seconds, window: true);
            }
        }
        if (decoderSelected is not null && video.Backend is { } backend && backend != previous)
        {
            var asset = file.Document.Assets.First(item => item.Id == id);
            decoderSelected(asset.Name, backend, video.FallbackReason);
        }
        return frame;
    }

    private double? NextVideoTime(ClipSample clip, TimelineSample sample, VideoSource video)
    {
        if (previewRecording.Value?.NextSeconds is not { } next || next >= clip.Clip.End ||
            pictureRequest.Value is not null)
        {
            return null;
        }
        // Video feedback and adjustment layers can still request intermediate frames. Keep the decoder from skipping past them.
        if (HasShaderHistory)
        {
            foreach (var track in sample.Tracks)
            {
                if (track.Clips.Any(item => item.Clip.Kind == ClipKind.Adjustment) ||
                    track.Clips.Contains(clip) && (track.Track.ParentId is not null || !CanOmitHistoryLayer(track)))
                {
                    return null;
                }
            }
        }
        var target = clip.Clip.SourceTime(next);
        return target > clip.SourceSeconds && target < video.DurationSeconds ? target : null;
    }

    private void PrefetchVideos(Dictionary<VideoSource, double?> targets)
    {
        foreach (var (source, target) in targets)
        {
            if (target is { } seconds)
            {
                _ = ReadAheadAsync(source, seconds, window: false);
            }
        }
    }

    private async Task ReadAheadAsync(VideoSource video, double seconds, bool window)
    {
        try
        {
            using var lease = lifetime.Enter(default);
            // Prefetch adjacent presentation timestamps for sequential playback. With a frame rate cap, request target timestamps directly to skip intermediate downloads and color conversions.
            await video.PrefetchAsync(seconds, window, lease.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Prefetch errors leave decoded frames intact. An actual request retries the decoder and reports failures through the normal path.
        }
    }
}
