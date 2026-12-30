using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<string, ShaderPlayback> shaderInstances = [];
    private readonly ComponentHistory<ShaderPlayback, ShaderCheckpoint> shaderCheckpoints;
    private readonly AsyncLocal<ShaderPlayback?> shaderFrame = new();
    private readonly SemaphoreSlim playbackGate = new(1, 1);

    private bool HasShaderHistory => materialPasses.Values.Any(program => program.UsesHistory) ||
        passes.Values.Any(pass => pass.UsesHistory);

    private bool CanOmitHistoryLayer(TrackSample track)
    {
        // 仅跳过预热帧中不可能写入当前合成历史的独立层。子合成根据自己的时钟单独恢复。
        // 图和生成器可以在运行时返回新的 DrawCommand.Material，必须照常求值。
        if (track.Track.Kind != TrackKind.Standard || track.Transition is not null || track.Clips.Length != 1)
        {
            return false;
        }
        var clip = track.Clips[0].Clip;
        return clip.Generator is null && !track.Track.Effects.Any(MayAdvance) && !clip.Effects.Any(MayAdvance);

        bool MayAdvance(EffectInstance effect) =>
            effect.UsesGraph || effect.Material is { } material &&
            (!materialPasses.TryGetValue(material.MaterialId, out var program) || program.UsesHistory);
    }

    private Action<SKCanvas> ScheduleShader(ShaderCall key, long frame, bool stateful, Action<SKCanvas?, ShaderHistory?> render)
    {
        if (stateful && shaderFrame.Value is { } playback)
        {
            return playback.Bind(key, frame, render);
        }
        return canvas => render(canvas, null);
    }

    private async Task<Action<SKCanvas>> ReplayShadersAsync(FrameContext frame, CancellationToken token, bool transparent,
        FramePreview? snapshot, PreviewRender? request, Action<CompositionFrameResults>? capture, SKCanvas? recording)
    {
        await playbackGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            var path = instancePath.Value ?? "";
            if (!shaderInstances.TryGetValue(path, out var playback))
            {
                playback = new(shaderCheckpoints);
                shaderInstances.Add(path, playback);
            }
            var mapped = file.Document.Range.Map(frame, SourceDuration);
            playback.Prepare(snapshot, mapped, request?.Simplified == true);
            if (playback.Context == frame && playback.Picture is { } cached)
            {
                if (playback.Results is { } results)
                {
                    capture?.Invoke(results);
                }
                if (playback.Recorded is null)
                {
                    return cached;
                }
                // 在锁内复制对不可变指令的引用。后续帧释放缓存时，已经交给调用方的画面仍可重绘。
                if (recording is not null)
                {
                    cached(recording);
                    return emptyLayer;
                }
                using var recorder = new SKPictureRecorder();
                cached(recorder.BeginRecording(SKRect.Create(Size.Width, Size.Height)));
                var copy = recorder.EndRecording();
                return canvas =>
                {
                    if (!lifetime.IsClosing)
                    {
                        canvas.DrawPicture(copy);
                    }
                };
            }

            shaderFrame.Value = playback;
            try
            {
                var index = playback.Seek(mapped.FrameIndex);
                if (request is not null)
                {
                    request.ReplayedFrames += mapped.FrameIndex - index;
                    request.CheckpointBytes = shaderCheckpoints.RetainedBytes;
                }
                var rate = frame.FrameRate;
                // 选段不重启动画时，按原始时钟预热。每个历史帧重采样素材、脚本、驱动、嵌套合成和关键帧。
                var pings = requestedPings.Value;
                requestedPings.Value = null;
                for (; index < mapped.FrameIndex; ++index)
                {
                    var delta = mapped.FrameIndex - index;
                    var earlier = frame with
                    {
                        FrameIndex = frame.FrameIndex - delta,
                        AnimationSeconds = frame.AnimationSeconds - delta * (double)rate.Denominator / rate.Numerator
                    };
                    // Complete 仍会读取反馈输入。逐步释放，避免长距离定位同时持有整段视频。
                    using var warmup = RecordingPreview ? new PreviewVideoLease() : null;
                    await ComposeFrameAsync(earlier, token, transparent, snapshot, request, null, warmup)
                        .ConfigureAwait(false);
                    playback.Complete(index, token);
                }
                requestedPings.Value = pings;
                CompositionFrameResults? completedFrame = null;
                var draw = await ComposeFrameAsync(frame, token, transparent, snapshot, request, result => completedFrame = result)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (recording is not null)
                {
                    // 根画面直接记录绘制指令。反馈仍在本帧完成，避免把所有轨道先合成到一张 CPU 位图。
                    using var recorder = new SKPictureRecorder();
                    draw(recorder.BeginRecording(SKRect.Create(Size.Width, Size.Height)));
                    playback.Complete(index, token);
                    var recorded = recorder.EndRecording();
                    playback.Publish(frame, canvas => canvas.DrawPicture(recorded), completedFrame, recorded);
                    recording.DrawPicture(recorded);
                    if (completedFrame is not null)
                    {
                        capture?.Invoke(completedFrame);
                    }
                    return emptyLayer;
                }
                // 延迟绘制的调用方可能在下一帧求值后才使用画面。只捕获最后的不可变像素，重放阶段不创建画布。
                using var surface = SKSurface.Create(new SKImageInfo(Size.Width, Size.Height))
                    ?? throw new InvalidOperationException(NanoVideo.Localization.LanguageCatalog.Get("PipelineShaderInput"));
                surface.Canvas.Clear(SKColors.Transparent);
                draw(surface.Canvas);
                playback.Complete(index, token);
                var image = surface.Snapshot();
                void Picture(SKCanvas canvas)
                {
                    if (!lifetime.IsClosing)
                    {
                        canvas.DrawImage(image, 0, 0);
                    }
                }
                playback.Publish(frame, Picture, completedFrame);
                if (completedFrame is not null)
                {
                    capture?.Invoke(completedFrame);
                }
                return Picture;
            }
            catch
            {
                playback.DiscardLive();
                throw;
            }
            finally
            {
                shaderFrame.Value = null;
            }
        }
        finally
        {
            playbackGate.Release();
        }
    }

    private void DisposeShaderPlayback()
    {
        foreach (var playback in shaderInstances.Values)
        {
            playback.Dispose();
        }
        shaderInstances.Clear();
    }
}
