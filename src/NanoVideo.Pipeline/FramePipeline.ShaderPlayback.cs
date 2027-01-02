using System.Diagnostics;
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
        // During warmup, skip only independent layers that cannot write this composition's history. Nested compositions restore on their own clocks.
        // Graphs and generators may return new DrawCommand.Material values at runtime. Evaluate them normally.
        if (track.Track.Kind != TrackKind.Standard || track.Transition is not null || track.Clips.Length != 1)
        {
            return false;
        }
        var clip = track.Clips[0].Clip;
        return clip.Generator is null && !track.Track.Effects.Any(MayAdvance) && !clip.Effects.Any(MayAdvance);

        bool MayAdvance(EffectInstance effect)
        {
            if (!effect.UsesGraph)
            {
                return effect.Material is { } material &&
                    (!materialPasses.TryGetValue(material.MaterialId, out var program) || program.UsesHistory);
            }
            // A pure particle graph advances its own exact 120 Hz clock on the next visible
            // frame. Keep any graph with input history or a possible downstream material.
            return effect.Role != EffectRole.VisualEffect || effect.Material is not null ||
                effect.Drivers.Count != 0 || effect.Bakes.Count != 0 ||
                evaluating.Value is { } edit && !edit.Authored.Graphs.SequenceEqual(file.Document.Graphs) ||
                !vfxPrograms.TryGetValue(effect.GraphId, out var vfx) || vfx.UsesContentMask ||
                vfx.Nodes.Any(node => node.Kind == "LoadMaterial" || node.MaterialId.HasValue);
        }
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
        FramePreview? snapshot, PreviewRender? request, Action<CompositionFrameResults>? capture, SKCanvas? recording, SKCanvas? output)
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
            // Only particle drawing changes with the effects toggle. A plain feedback
            // composition can retain its exact checkpoints across drag and release.
            playback.Prepare(snapshot, mapped, hasParticleDrawing && request?.Simplified == true, transparent);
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
                // Copy references to immutable commands under the lock so callers can redraw frames after later frames evict the cache.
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
                var restores = playback.RestoredCheckpoints;
                var index = playback.Seek(mapped.FrameIndex);
                long? scrubTarget = previewRecording.Value?.Seek is null ? null : mapped.FrameIndex;
                if (request is not null)
                {
                    request.ReplayedFrames += mapped.FrameIndex - index;
                    request.FeedbackRestores += playback.RestoredCheckpoints - restores;
                }
                var recovering = index < mapped.FrameIndex && previewRecording.Value is { NextSeconds: not null, Seek: null };
                var video = (scrubTarget.HasValue || recovering) && request is null or { Divisor: 1 }
                    ? PreparePreviewVideo(snapshot?.Engine ?? engine, mapped.SourceSeconds, request, token)
                    : null;
                var rate = frame.FrameRate;
                // If the selection retains animation time, warm up on the original clock. Resample media, scripts, drivers, nested compositions and keyframes on every historical frame.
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
                    // Complete still reads feedback inputs. Release them one step at a time so long seeks do not retain the entire video.
                    using var warmup = RecordingPreview || exportRecording.Value is not null ? new PreviewVideoLease() : null;
                    var started = request is null ? 0 : Stopwatch.GetTimestamp();
                    var scripts = request?.Script ?? TimeSpan.Zero;
                    var calls = request?.ScriptCalls ?? 0;
                    await ComposeFrameAsync(earlier, token, transparent, snapshot, request, null, warmup)
                        .ConfigureAwait(false);
                    playback.Complete(index, token, scrubTarget);
                    if (request is not null)
                    {
                        request.FeedbackReplay += Stopwatch.GetElapsedTime(started);
                        request.FeedbackSteps++;
                        request.FeedbackScripts += request.Script - scripts;
                        request.FeedbackScriptCalls += request.ScriptCalls - calls;
                    }
                    // Honor supersession only after a full root step. Closing still discards partial history.
                    if (recording is not null &&
                        previewRecording.Value is { Work: not null, Interrupted.IsCancellationRequested: true })
                    {
                        return emptyLayer;
                    }
                }
                // The actual read joins the decoder's serialized cache by source and PTS. Let unrelated
                // properties and tracks start while the prefetch is still running.
                if (video is not null && previewRecording.Value?.Seek?.Token.IsCancellationRequested == true)
                {
                    return emptyLayer;
                }
                requestedPings.Value = pings;
                CompositionFrameResults? completedFrame = null;
                var draw = await ComposeFrameAsync(frame, token, transparent, snapshot, request, result => completedFrame = result)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (recording is not null)
                {
                    // Record root drawing commands directly and finish feedback within this frame to avoid compositing all tracks into a CPU bitmap first.
                    using var recorder = new SKPictureRecorder();
                    draw(recorder.BeginRecording(SKRect.Create(Size.Width, Size.Height)));
                    playback.Complete(index, token, scrubTarget);
                    var recorded = recorder.EndRecording();
                    playback.Publish(frame, canvas => canvas.DrawPicture(recorded), completedFrame, recorded);
                    recording.DrawPicture(recorded);
                    if (completedFrame is not null)
                    {
                        capture?.Invoke(completedFrame);
                    }
                    return emptyLayer;
                }
                // Keep the same isolated, platform-native surface for immediate and deferred draws.
                // Drawing straight into the encoder's BGRA surface can change blend rounding.
                if (output is not null && request is not null)
                {
                    request.ExportDrawStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                }
                if (GpuRenderSession.Current is { } gpu)
                {
                    var info = new SKImageInfo(Size.Width, Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                    if (output is not null)
                    {
                        gpu.RecordLayer(output, info, draw);
                        playback.Complete(index, token, scrubTarget);
                        playback.ForgetPicture();
                        return emptyLayer;
                    }
                    using var layer = gpu.RenderImage(info, draw);
                    playback.Complete(index, token, scrubTarget);
                    using var recorder = new SKPictureRecorder();
                    recorder.BeginRecording(SKRect.Create(Size.Width, Size.Height)).DrawImage(layer, 0, 0);
                    var recorded = recorder.EndRecording();
                    void DrawLayer(SKCanvas canvas) => canvas.DrawPicture(recorded);
                    playback.Publish(frame, DrawLayer, completedFrame, recorded);
                    if (completedFrame is not null)
                    {
                        capture?.Invoke(completedFrame);
                    }
                    return DrawLayer;
                }
                using var surface = SKSurface.Create(new SKImageInfo(Size.Width, Size.Height))
                    ?? throw new InvalidOperationException(NanoVideo.Localization.LanguageCatalog.Get("PipelineShaderInput"));
                surface.Canvas.Clear(SKColors.Transparent);
                draw(surface.Canvas);
                playback.Complete(index, token, scrubTarget);
                if (output is not null)
                {
                    using var snapshotImage = surface.Snapshot();
                    output.DrawImage(snapshotImage, 0, 0);
                    playback.ForgetPicture();
                    return emptyLayer;
                }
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
            if (request is not null)
            {
                request.CheckpointBytes = shaderCheckpoints.RetainedBytes;
            }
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
