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

    private Task? PrepareScrubVideo(TimelineEngine timeline, VideoTime time, PreviewRender? profile, CancellationToken token)
    {
        if (videos.Count == 0 || previewRecording.Value is not { Work: { } work, Seek: { } seek })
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
                var ready = PrepareAsync(source, seconds);
                work.PendingVideo = (source, seconds, ready);
                return ready;
            }
        }
        return null;

        async Task PrepareAsync(VideoSource video, double seconds)
        {
            var started = profile is null ? 0 : Stopwatch.GetTimestamp();
            try
            {
                var frame = await seek.Frames.AcquireOriginalAsync(video, seconds, null, token, seek.Token,
                    GpuRenderSession.Current?.Device ?? 0).ConfigureAwait(false);
                frame.Release();
            }
            catch (Exception error) when (error is OperationCanceledException or InvalidDataException or IOException)
            {
                // Retry on demand. Speculation must not make an unused input mandatory.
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
        // Let independent work run first. A second request made before publication would miss
        // the interval cache, queue behind the same decoder and convert the same frame twice.
        if (previewRecording.Value?.Work?.PendingVideo is { } pending &&
            pending.Source == video && pending.Seconds == seconds)
        {
            await pending.Ready.ConfigureAwait(false);
            // A canceled prefetch must not be retried as a blocking read for an obsolete
            // landing. The caller discards the incomplete step and keeps finished checkpoints.
            previewRecording.Value.Seek?.Token.ThrowIfCancellationRequested();
        }
        if (allowScale && profile is { Divisor: > 1, Exact: false } request)
        {
            frame = new(await proxies.ReadAsync(video, seconds, request, token).ConfigureAwait(false));
        }
        else if (GpuRenderSession.Current is { } session &&
                 (previewRecording.Value ?? exportRecording.Value) is { VideoLease: { } gpuLease } recordingGpu)
        {
            var superseded = recordingGpu.Work is not null && shaderFrame.Value is null
                ? recordingGpu.Seek?.Token ?? default : default;
            frame = recordingGpu.Seek is { } seek
                ? await seek.Frames.AcquireOriginalAsync(video, seconds, profile, token, superseded, session.Device)
                    .ConfigureAwait(false)
                : await video.AcquireGpuFrameAsync(seconds, session.Device, token, superseded).ConfigureAwait(false);
            gpuLease.Hold(frame);
            if (recordingGpu.NextSeconds.HasValue)
            {
                recordingGpu.TrackVideo(video, next);
            }
        }
        else if (previewRecording.Value is { VideoLease: { } lease } preview)
        {
            frame = preview.Seek is { } seek
                ? await seek.Frames.AcquireOriginalAsync(video, seconds, profile, token,
                    preview.Work is not null && shaderFrame.Value is null ? seek.Token : default).ConfigureAwait(false)
                : await video.AcquireFrameAsync(seconds, token).ConfigureAwait(false);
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

    private async Task ReadAheadAsync(VideoSource video, double seconds, bool window)
    {
        try
        {
            using var lease = lifetime.Enter(default);
            // Prefetch adjacent presentation timestamps for sequential playback. With a frame rate cap, request target timestamps directly to skip intermediate downloads and color conversions.
            if (GpuRenderSession.Current is { } gpu)
            {
                using var access = gpu.Acquire();
                var frame = await video.AcquireGpuFrameAsync(seconds, gpu.Device, lease.Token).ConfigureAwait(false);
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
