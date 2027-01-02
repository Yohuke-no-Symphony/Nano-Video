using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Rendering;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<VideoSource, string> reportedDecoders = [];

    internal (long Conversions, long Seeks, long Canceled, long Hits, long Bytes) VideoActivity =>
        (videos.Values.Sum(v => v.ConvertedFrames), videos.Values.Sum(v => v.RandomSeeks),
            videos.Values.Sum(v => v.SupersededReads), scrubFrames.NeighborHits, scrubFrames.NeighborBytes);

    private Task? PreparePreviewVideo(TimelineEngine timeline, VideoTime time, PreviewRender? profile, CancellationToken token)
    {
        if (videos.Count == 0 || previewRecording.Value is not { Work: { PendingVideo: null } work } recording)
        {
            return null;
        }
        // Source time is a property of the clip, independent of animated transforms. Never
        // speculate across shared decoders, transitions, adjustment inputs or shader bindings.
        var tracks = timeline.At(time, null).Tracks;
        if (tracks.Any(track => track.Clips.Any(item => item.Clip.Kind == ClipKind.Adjustment)))
        {
            return null;
        }
        foreach (var track in tracks)
        {
            if (!track.PictureVisible || track.Track.ParentId is not null || !CanOmitHistoryLayer(track) ||
                !track.Clips[0].Clip.HasPicture ||
                track.Clips[0].Clip is not { Kind: ClipKind.Video, ContentDisabled: false, AssetId: { } id } || !videos.TryGetValue(id, out var source) ||
                timeline.Sequence.Tracks.SelectMany(t => t.Clips).Count(c => c.AssetId == id) != 1 ||
                materials.Values.Any(m => m.Textures.ContainsValue(id)) ||
                ProjectReferences.Effects(timeline.Sequence).Any(e =>
                    e.Material?.Textures.ContainsValue(id) == true || e.BindingSources().Contains(id)))
            {
                continue;
            }
            var seconds = track.Clips[0].SourceSeconds;
            if (seconds >= 0 && seconds < source.DurationSeconds)
            {
                var device = GpuRenderSession.Current?.Device ?? 0;
                var ready = PrepareAsync(source, seconds, device);
                work.PendingVideo = (source, seconds, device, ready);
                return ready;
            }
        }
        return null;

        async Task<VideoFrameStorage?> PrepareAsync(VideoSource video, double seconds, nint device)
        {
            var started = profile is null ? 0 : Stopwatch.GetTimestamp();
            try
            {
                if (recording.Seek is not { } seek)
                {
                    // During playback recovery, keep the sequential decoder and its exact
                    // cursor. Only the independent final input overlaps feedback replay.
                    return device == 0
                        ? await video.AcquireFrameAsync(seconds, token, recording.Interrupted).ConfigureAwait(false)
                        : await video.AcquireGpuFrameAsync(seconds, device, token, recording.Interrupted).ConfigureAwait(false);
                }
                var frame = await seek.Frames.AcquireOriginalAsync(video, seconds, profile, token, seek.Token,
                    device, prefetch: true).ConfigureAwait(false);
                try
                {
                    if (!seek.Token.IsCancellationRequested && video.NextScrubNeighbor(device, frame) is { } next)
                    {
                        _ = ReadAheadAsync(video, next, window: true, seek.Frames);
                    }
                    return frame;
                }
                catch
                {
                    frame.Release();
                    throw;
                }
            }
            catch (Exception error) when (error is OperationCanceledException or InvalidDataException or IOException)
            {
                // Retry on demand. Speculation must not make an unused input mandatory.
                return null;
            }
            finally
            {
                if (profile is not null)
                {
                    profile.ScrubPrefetch = Stopwatch.GetElapsedTime(started);
                }
            }
        }
    }

    private async Task<VideoFrameStorage> ReadFrameAsync(Guid id, VideoSource video, double seconds, CancellationToken token,
        bool allowScale = true, double? next = null)
    {
        var profile = renderRequest.Value;
        var started = profile is null ? 0 : Stopwatch.GetTimestamp();
        VideoFrameStorage frame;
        // Keep the exact result until the recording completes, even if the interval cache
        // evicts it or a single frame exceeds the available budget.
        VideoFrameStorage? prepared = null;
        if (previewRecording.Value?.Work?.PendingVideo is { } pending &&
            pending.Source == video && pending.Seconds == seconds && pending.Device == (GpuRenderSession.Current?.Device ?? 0))
        {
            var ready = pending.Ready.IsCompleted;
            prepared = await pending.Ready.ConfigureAwait(false);
            if (profile is not null)
            {
                profile.PrefetchReadyOnDemand = ready;
                if (!ready)
                {
                    profile.ScrubVideoWait += Stopwatch.GetElapsedTime(started);
                }
            }
            // A canceled prefetch must not be retried as a blocking read for an obsolete
            // landing. The caller discards the incomplete step and keeps finished checkpoints.
            previewRecording.Value.Interrupted.ThrowIfCancellationRequested();
        }
        if (allowScale && profile is { Divisor: > 1, Exact: false } request)
        {
            frame = new(await proxies.ReadAsync(video, seconds, request, token).ConfigureAwait(false));
        }
        else if (GpuRenderSession.Current is { } session &&
                 (previewRecording.Value ?? exportRecording.Value) is { VideoLease: { } gpuLease } recordingGpu)
        {
            var superseded = recordingGpu.Work is not null && shaderFrame.Value is null
                ? recordingGpu.Interrupted : default;
            frame = prepared?.Retain() ?? (recordingGpu.Seek is { } seek
                ? await seek.Frames.AcquireOriginalAsync(video, seconds, profile, token, superseded, session.Device)
                    .ConfigureAwait(false)
                : await video.AcquireGpuFrameAsync(seconds, session.Device, token, superseded).ConfigureAwait(false));
            gpuLease.Hold(frame);
            if (recordingGpu.NextSeconds.HasValue)
            {
                recordingGpu.TrackVideo(video, next);
            }
        }
        else if (previewRecording.Value is { VideoLease: { } lease } preview)
        {
            frame = prepared?.Retain() ?? (preview.Seek is { } seek
                ? await seek.Frames.AcquireOriginalAsync(video, seconds, profile, token,
                    preview.Work is not null && shaderFrame.Value is null ? seek.Token : default).ConfigureAwait(false)
                : await video.AcquireFrameAsync(seconds, token).ConfigureAwait(false));
            lease.Hold(frame);
        }
        else if (exportRecording.Value is { VideoLease: { } output } export)
        {
            frame = await video.AcquireFrameAsync(seconds, token).ConfigureAwait(false);
            output.Hold(frame);
            if (export.NextSeconds.HasValue)
            {
                export.TrackVideo(video, next);
            }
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
            if (frame.Texture != 0)
            {
                profile.GpuVideoFrames++;
            }
            else
            {
                profile.CpuVideoFrames++;
                if (GpuRenderSession.Current is not null)
                {
                    profile.VideoFallbackReason ??= video.FallbackReason ?? "Video source returned CPU pixels";
                }
            }
        }
        if (GpuRenderSession.Current is null && previewRecording.Value is { } recording &&
            (recording.Seek is null || recording.NextSeconds.HasValue) &&
            profile is not { Divisor: > 1 })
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
        if (decoderSelected is not null && video.Backend is { } backend && reportedDecoders.GetValueOrDefault(video) != backend)
        {
            reportedDecoders[video] = backend;
            var asset = file.Document.Assets.First(item => item.Id == id);
            decoderSelected(asset.Name, backend, video.FallbackReason);
        }
        return frame;
    }

    private double? NextVideoTime(ClipSample clip, TimelineSample sample, VideoSource video)
    {
        if ((previewRecording.Value ?? exportRecording.Value)?.NextSeconds is not { } next || next >= clip.Clip.End ||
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

    private async Task ReadAheadAsync(VideoSource video, double seconds, bool window, PreviewVideoFrames? scrub = null)
    {
        try
        {
            using var lease = lifetime.Enter(default);
            // Prefetch adjacent presentation timestamps for sequential playback. With a frame rate cap, request target timestamps directly to skip intermediate downloads and color conversions.
            if (GpuRenderSession.Current is { } gpu)
            {
                using var access = gpu.Acquire();
                var frame = scrub is null
                    ? await video.AcquireGpuFrameAsync(seconds, gpu.Device, lease.Token).ConfigureAwait(false)
                    : await scrub.AcquireOriginalAsync(video, seconds, null, lease.Token, device: gpu.Device).ConfigureAwait(false);
                frame.Release();
            }
            else
            {
                await video.PrefetchAsync(seconds, window, lease.Token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Prefetch errors leave decoded frames intact. An actual request retries the decoder and reports failures through the normal path.
        }
    }
}
