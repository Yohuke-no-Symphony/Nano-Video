using System.Diagnostics;
using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private static readonly Action<SKCanvas> emptyLayer = _ => { };
    private readonly AsyncLocal<PreviewRender?> renderRequest = new();
    private readonly AsyncLocal<PreviewRecording?> previewRecording = new();
    private readonly AsyncLocal<PreviewRecording?> exportRecording = new();
    private bool RecordingPreview => previewRecording.Value is not null;
    internal bool SimplifiedPreview => renderRequest.Value?.Simplified == true;

    public Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token) =>
        EvaluateAsync(frame, token, false, preview);

    public Task<Action<SKCanvas>> EvaluateExportAsync(FrameContext frame, bool transparent, CancellationToken token) =>
        EvaluateAsync(frame, token, transparent, null);

    public async Task DrawExportAsync(FrameContext frame, bool transparent, SKCanvas canvas, CancellationToken token,
        PreviewRender? timings = null)
    {
        if (timings is { OutputDivisor: not 1 } or { Simplified: true })
        {
            throw new ArgumentException(nameof(timings));
        }
        using var lifetimeLease = lifetime.Enter(token);
        using var video = new PreviewVideoLease();
        await using var work = new PreviewWork(Size, lifetimeLease.Token);
        var rate = frame.FrameRate;
        var next = file.Document.Range.Start + (frame.FrameIndex + 1) * (double)rate.Denominator / rate.Numerator;
        exportRecording.Value = new(work, nextSeconds: next, videoLease: video);
        var draw = await EvaluateAsync(frame, lifetimeLease.Token, transparent, null, timings,
            output: canvas).ConfigureAwait(false);
        lifetimeLease.Token.ThrowIfCancellationRequested();
        if (timings is { ExportDrawStarted: 0 })
        {
            timings.ExportDrawStarted = Stopwatch.GetTimestamp();
        }
        draw(canvas);
    }

    public Task<Action<SKCanvas>> EvaluatePreviewAsync(FrameContext frame, CancellationToken token, PreviewRender? request) =>
        EvaluatePreviewAsync(frame, token, request, transparent: false);

    internal async Task<Action<SKCanvas>> EvaluatePreviewAsync(FrameContext frame, CancellationToken token,
        PreviewRender? request, bool transparent)
    {
        if (!CanScalePreview)
        {
            request?.UseOriginal();
        }
        requestedPings.Value = AssetPingRequested is null ? null : [];
        var render = await EvaluateAsync(frame, token, transparent, preview, request,
            compositions.Count == 0 && rigs.Count == 0 ? null : PublishInstances).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        PublishPings();
        return render;
    }

    internal async Task<SKPicture> RecordCandidateAsync(FrameContext frame, CancellationToken token, PreviewRender profile)
    {
        using var lease = lifetime.Enter(token);
        using var scope = previewGpu.Value?.Activate();
        return await RecordPreviewAsync(frame, lease.Token, profile, transparent: true).ConfigureAwait(false);
    }

    internal async Task<(SKPicture Picture, GpuTexture? Texture)> PrepareDisplayAsync(FrameContext frame,
        CancellationToken token, PreviewRender? request, long? nextSourceFrame, CancellationToken? seek,
        SKPicture? candidate = null, CancellationToken superseded = default)
    {
        var picture = candidate;
        try
        {
            superseded.ThrowIfCancellationRequested();
            using var lease = lifetime.Enter(token);
            var gpu = previewGpu.Value;
            using var scope = gpu?.Activate();
            picture ??= await RecordPreviewAsync(frame, lease.Token, request, nextSourceFrame, seek, true, superseded)
                .ConfigureAwait(false);
            // Finish the active simulation step without canceling its script worker. A superseded
            // playback recording can be discarded before allocating and submitting a GPU texture.
            superseded.ThrowIfCancellationRequested();
            if (gpu is null)
            {
                return (picture, null);
            }
            lease.Token.ThrowIfCancellationRequested();
            seek?.ThrowIfCancellationRequested();
            var size = request?.OutputSize(Size) ?? Size;
            var started = request is null ? 0 : Stopwatch.GetTimestamp();
            var texture = gpu.Submit(new(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul), canvas =>
            {
                canvas.Scale(size.Width / (float)Size.Width, size.Height / (float)Size.Height);
                canvas.DrawPicture(picture);
            });
            if (request is not null)
            {
                request.GpuCompose = Stopwatch.GetElapsedTime(started);
            }
            return (picture, texture);
        }
        catch
        {
            picture?.Dispose();
            throw;
        }
    }

    internal async Task<SKPicture> RecordPreviewAsync(FrameContext frame, CancellationToken token, PreviewRender? request,
        long? nextSourceFrame = null, CancellationToken? seek = null, bool transparent = false,
        CancellationToken superseded = default)
    {
        using var lease = lifetime.Enter(token);
        // Wait for all parallel draws to finish before returning source pixels that Skia has yet to retain.
        using var videoLease = new PreviewVideoLease();
        await using var work = new PreviewWork(Size, lease.Token);
        var rate = frame.FrameRate;
        if (nextSourceFrame is null && seek is null && GpuRenderSession.Current is not null)
        {
            nextSourceFrame = frame.FrameIndex + 1;
        }
        double? next = nextSourceFrame is { } index && index > frame.FrameIndex
            ? file.Document.Range.Start + index * (double)rate.Denominator / rate.Numerator : null;
        var interrupted = seek ?? superseded;
        interrupted.ThrowIfCancellationRequested();
        previewRecording.Value = new(work, nextSeconds: next, videoLease: videoLease,
            seek: seek is { } interactive ? (interactive, scrubFrames) : null) { Interrupted = interrupted };
        requestedPings.Value = AssetPingRequested is null ? null : [];
        if (!CanScalePreview)
        {
            request?.UseOriginal();
        }
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(SKRect.Create(Size.Width, Size.Height));
        var render = await EvaluateAsync(frame, token, transparent, preview, request,
            compositions.Count == 0 && rigs.Count == 0 ? null : PublishInstances, canvas).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        interrupted.ThrowIfCancellationRequested();
        render(canvas);
        var picture = recorder.EndRecording();
        PublishPings();
        return picture;
    }

    private async Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token, bool transparent,
        FramePreview? snapshot, PreviewRender? request = null, Action<CompositionFrameResults>? capture = null,
        SKCanvas? recording = null, SKCanvas? output = null)
    {
        using var lease = lifetime.Enter(token);
        if (!HasShaderHistory)
        {
            if (previewRecording.Value is { Work: not null, Seek: not null } &&
                request is null or { OutputDivisor: 1, Simplified: false })
            {
                var mapped = file.Document.Range.Map(frame, SourceDuration);
                _ = PreparePreviewVideo(snapshot?.Engine ?? engine, mapped.SourceSeconds, request, lease.Token);
            }
            var count = materialPasses.Count;
            CompositionFrameResults? results = null;
            var draw = await ComposeFrameAsync(frame, lease.Token, transparent, snapshot, request,
                capture is null ? null : value => results = value).ConfigureAwait(false);
            lease.Token.ThrowIfCancellationRequested();
            // A script can assign feedback material to DrawCommand during evaluation. On first discovery, discard pending draws and rebuild history in source time.
            if (count == materialPasses.Count || !HasShaderHistory)
            {
                if (results is not null)
                {
                    capture?.Invoke(results);
                }
                return draw;
            }
        }
        // Keep feedback pixels independent of the presentation scale, including dynamically bound passes.
        request?.UseOriginal();
        var picture = await ReplayShadersAsync(frame, lease.Token, transparent, snapshot, request, capture, recording, output)
            .ConfigureAwait(false);
        lease.Token.ThrowIfCancellationRequested();
        return picture;
    }

    private async Task<Action<SKCanvas>> ComposeFrameAsync(FrameContext frame, CancellationToken token, bool transparent,
        FramePreview? snapshot, PreviewRender? request, Action<CompositionFrameResults>? capture,
        PreviewVideoLease? warmup = null)
    {
        token.ThrowIfCancellationRequested();
        // Only intermediate frames in the root recording may omit independent layers. Isolate warmup results for nested compositions and evaluate each on its source clock.
        var historyOnly = warmup is not null && previewRecording.Value?.Work is not null;
        if (warmup is not null)
        {
            if (exportRecording.Value is not null)
            {
                exportRecording.Value = new(isWarmup: true, videoLease: warmup);
            }
            else
            {
                previewRecording.Value = new(isWarmup: true, videoLease: warmup, seek: previewRecording.Value?.Seek);
            }
        }
        frame = file.Document.Range.Map(frame, SourceDuration);
        evaluating.Value = snapshot;
        evaluatedRigs.Value = capture is not null && rigs.Count > 0 ? [] : null;
        renderRequest.Value = request;
        var current = snapshot?.Engine ?? engine;
        var inputs = snapshot is null ? propertySet : snapshot.Properties;
        frame = Describe(frame, current);
        var properties = inputs is null ? null : await EvaluatePropertiesAsync(inputs, frame, token).ConfigureAwait(false);
        var sample = current.At(frame.SourceSeconds, properties);
        Dictionary<Guid, CompositionFrameResults>? children = capture is not null && compositions.Count > 0 ? [] : null;
        var result = await ComposeTracks(frame, sample, token, children, historyOnly).ConfigureAwait(false);
        if ((previewRecording.Value ?? exportRecording.Value)?.VideoTargets is { } targets)
        {
            PrefetchVideos(targets);
        }
        if (capture is not null)
        {
            token.ThrowIfCancellationRequested();
            var drivers = transparent ? properties?.CaptureDriverResults() : null;
            capture(new(snapshot, frame.SourceSeconds, drivers, children?.AsReadOnly(), evaluatedRigs.Value?.AsReadOnly()));
        }
        return canvas =>
        {
            gate.EnterReadLock();
            try
            {
                if (!lifetime.IsClosing)
                {
                    if (!transparent)
                    {
                        using var background = new SKPaint { Color = new(15, 18, 23) };
                        canvas.DrawRect(SKRect.Create(Size.Width, Size.Height), background);
                    }
                    result(canvas);
                }
            }
            finally
            {
                gate.ExitReadLock();
            }
        };
    }

    private ValueTask<Action<SKCanvas>> ComposeTracks(FrameContext frame, TimelineSample sample, CancellationToken token,
        Dictionary<Guid, CompositionFrameResults>? instances = null, bool historyOnly = false)
    {
        var layers = sample.Tracks.Where(t => t.PictureVisible &&
                (t.Track.Kind == TrackKind.Group || t.Clips.Length > 0 && t.Clips[0].Clip.HasPicture))
            .Reverse().OrderBy(order.Resolve).ToLookup(t => t.Track.ParentId);
        // An adjustment layer reads all underlying layers in the group, preventing independent sibling culling. Explicit graph reads still use the full sample.
        var independent = historyOnly && !layers[null].Any(t => t.Clips.Any(c => c.Clip.Kind == ClipKind.Adjustment));
        async ValueTask<Action<SKCanvas>> Group(Guid? parent)
        {
            List<Action<SKCanvas>> children = [];
            foreach (var track in layers[parent])
            {
                token.ThrowIfCancellationRequested();
                if (independent && parent is null && CanOmitHistoryLayer(track))
                {
                    if (renderRequest.Value is { } profile)
                    {
                        profile.OmittedHistoryLayers++;
                        if (track.Track.Effects.Any(effect => effect.Role == EffectRole.VisualEffect) ||
                            track.Clips[0].Clip.Effects.Any(effect => effect.Role == EffectRole.VisualEffect))
                        {
                            profile.OmittedParticleLayers++;
                        }
                    }
                    continue;
                }
                Action<SKCanvas> picture;
                if (track.Track.Kind == TrackKind.Group)
                {
                    picture = await Group(track.Track.Id).ConfigureAwait(false);
                }
                else
                {
                    // Both sides of an adjustment layer use the same underlying composite. At a cut with a regular clip, preserve that composite beneath the clip too.
                    Action<SKCanvas>? backdrop = null;
                    if (Array.Exists(track.Clips, clip => clip.Clip.Kind == ClipKind.Adjustment && !clip.Clip.ContentDisabled))
                    {
                        backdrop = Compose(children.ToArray());
                        children.Clear();
                    }
                    var terminal = independent && parent is null && track is
                    {
                        Track: { Kind: TrackKind.Standard, Effects.Length: 0 },
                        Transition: null, Clips: [{ Clip: { Generator: not null, Effects.Length: 0 } }]
                    };
                    picture = await Endpoint(track.Clips[0], backdrop, frame, sample, token, instances, terminal).ConfigureAwait(false);
                    if (track.Transition is { } cut && track.Clips.Length == 2)
                    {
                        var next = await Endpoint(track.Clips[1], backdrop, frame, sample, token, instances).ConfigureAwait(false);
                        picture = cut.Effect.Enabled && (cut.Effect.UsesGraph || cut.Effect.Material is not null)
                            ? await RunGraph(cut.Effect, frame, sample, track.Progress * cut.Duration, picture,
                                token, next, track.Progress).ConfigureAwait(false)
                            : track.Progress < .5 ? picture : next;
                    }
                }
                var plan = ComponentRenderPlan.For(track.Track.Effects);
                picture = await ApplyEffects(picture, plan.Local, frame, sample, sample.Seconds, token).ConfigureAwait(false);
                picture = await Process(picture, track.Transform, plan.Canvas, frame, sample, sample.Seconds, token)
                    .ConfigureAwait(false);
                children.Add(picture);
            }
            return children.Count == 1 ? children[0] : Compose(children);
        }

        return Group(null);
    }

    private async ValueTask<Action<SKCanvas>> Endpoint(ClipSample clip, Action<SKCanvas>? backdrop, FrameContext frame,
        TimelineSample sample, CancellationToken token, Dictionary<Guid, CompositionFrameResults>? instances, bool terminal = false)
    {
        if (backdrop is null || clip.Clip.Kind != ClipKind.Adjustment || clip.Clip.ContentDisabled)
        {
            var picture = await Picture(clip, frame, sample, token, instances, terminal).ConfigureAwait(false);
            return backdrop is null ? picture : Compose([backdrop, picture]);
        }
        frame = frame with { ClipSeconds = clip.LocalSeconds + clip.Clip.LocalOffset, ClipSourceSeconds = clip.SourceSeconds };
        var layer = sample.Layer(clip.Clip, clip.LocalSeconds);
        var plan = ComponentRenderPlan.For(layer.Effects);
        var local = await ApplyEffects(backdrop, plan.Local, frame, sample, clip.LocalSeconds, token).ConfigureAwait(false);
        var processed = await Process(local, clip.Transform with { Opacity = 1 }, plan.Canvas, frame, sample,
            clip.LocalSeconds, token).ConfigureAwait(false);
        var adjusted = Adjustment(backdrop, processed, layer, clip.Transform.Opacity);
        return await ApplyEdges(plan, adjusted, backdrop, clip, frame, sample, token).ConfigureAwait(false);
    }

    private Action<SKCanvas> Adjustment(Action<SKCanvas> original, Action<SKCanvas> adjusted, Clip layer, double opacity)
    {
        if (opacity <= 0)
        {
            return original;
        }
        if (opacity >= 1 && layer.Mask is not { Disabled: false })
        {
            return adjusted;
        }
        // Interpolate premultiplied pixels. Source-over would increase the alpha of a transparent group.
        return canvas =>
        {
            using var restore = new SKAutoCanvasRestore(canvas);
            using var white = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255)) };
            using var erase = new SKPaint { BlendMode = SKBlendMode.DstOut };
            using var add = new SKPaint { Color = white.Color, BlendMode = SKBlendMode.Plus };
            void Masked(Action<SKCanvas> draw)
            {
                if (layer.Mask is { } mask)
                {
                    ShapePass.Mask(canvas, ContentBounds(layer), mask, draw);
                }
                else
                {
                    draw(canvas);
                }
            }
            canvas.SaveLayer();
            original(canvas);
            canvas.SaveLayer(erase);
            Masked(target => target.DrawRect(SKRect.Create(Size.Width, Size.Height), white));
            canvas.Restore();
            canvas.SaveLayer(add);
            Masked(adjusted);
            canvas.Restore();
            canvas.Restore();
        };
    }

    private async ValueTask<Action<SKCanvas>> Picture(ClipSample clip, FrameContext frame, TimelineSample sample,
        CancellationToken token, Dictionary<Guid, CompositionFrameResults>? instances, bool terminal)
    {
        frame = frame with { ClipSeconds = clip.LocalSeconds + clip.Clip.LocalOffset, ClipSourceSeconds = clip.SourceSeconds };
        Action<SKCanvas> draw = emptyLayer;
        var source = clip.Clip is { ContentDisabled: false, Text: { } caption }
            ? clip.Clip with { Text = fonts.Resolve(caption, file.Document.Resources) } : clip.Clip;
        var layer = sample.Layer(source, clip.LocalSeconds);
        var bounds = ContentBounds(layer);
        if (layer.ContentDisabled)
        {
            draw = emptyLayer;
        }
        else if (layer.Kind == ClipKind.Composition)
        {
            draw = await ComposeTimelineAsync(clip, layer.Box, sample.Properties, token, instances).ConfigureAwait(false);
        }
        else if (layer.Rig is { } instance)
        {
            var rig = rigs[layer.Id];
            var pose = await EvaluateRigAsync(rig, clip, instance, token).ConfigureAwait(false);
            if (evaluatedRigs.Value is { } results)
            {
                results[layer.Id] = pose;
            }
            draw = canvas => modules.Rigs.Draw(canvas, bounds, rig.Binding, pose, images);
        }
        else if (layer.Text is { } text)
        {
            frame = frame with { Text = TextTimingSnapshot.At(layer, clip.LocalSeconds) };
            var timing = ComponentMotion.Timing(layer, clip.LocalSeconds);
            var motion = ComponentMotion.Text(layer, clip.LocalSeconds, sample.Properties);
            var profile = renderRequest.Value;
            draw = canvas =>
            {
                var start = profile is null ? 0 : Stopwatch.GetTimestamp();
                TextPass.Draw(canvas, bounds, text, frameSize: new(Size.Width, Size.Height), motion: motion, fonts: fonts, timing: timing);
                profile?.IncludeText(start);
            };
        }
        else if (layer.Shape is { } shape)
        {
            draw = canvas => ShapePass.Draw(canvas, bounds, shape);
        }
        else if (clip.Clip.Generator is { } generator)
        {
            draw = await RunGraph(generator, frame, sample, clip.LocalSeconds, draw, token,
                historyOnly: terminal && layer.Effects.Length == 0).ConfigureAwait(false);
        }
        else if (clip.Clip.AssetId is { } id)
        {
            if (importedImages.TryGetValue(id, out var image))
            {
                var placement = Placement(layer, image);
                var divisor = renderRequest.Value?.Divisor ?? 1;
                var allowLossy = divisor > 1 && renderRequest.Value?.Exact != true;
                var crop = layer.Box?.Fit == ImageFit.Cover;
                draw = canvas => DrawPlacedImage(canvas, image, placement, crop, divisor, allowLossy);
                if (RecordingPreview || exportRecording.Value is not null)
                {
                    draw = new ImageLayer(draw, new(image, placement, crop, divisor, allowLossy)).Draw;
                }
            }
            else if (videos.TryGetValue(id, out var video))
            {
                VideoTime time = layer.ExtendSource ? Math.Min(clip.SourceSeconds, Math.BitDecrement(video.DurationSeconds)) : clip.SourceSeconds;
                var next = NextVideoTime(clip, sample, video);
                var decoded = await ReadFrameAsync(id, video, time, token, next: next).ConfigureAwait(false);
                if ((RecordingPreview || exportRecording.Value is not null) && layer.Box is null && decoded.Frame.Width == Size.Width &&
                    decoded.Frame.Height == Size.Height)
                {
                    draw = new VideoLayer(decoded).Draw;
                }
                else
                {
                    draw = canvas =>
                    {
                        using var pixels = VideoPixels.Borrow(decoded);
                        DrawPlacedImage(canvas, pixels, LayerLayout.Place(Size, layer.Box, new(video.Width, video.Height)),
                            layer.Box?.Fit == ImageFit.Cover);
                    };
                }
            }
        }
        var plan = ComponentRenderPlan.For(layer.Effects);
        if (plan.Material is { Material: not null } contentMaterial && !layer.ContentDisabled)
        {
            draw = await RunGraph(contentMaterial, frame, sample, clip.LocalSeconds, draw, token).ConfigureAwait(false);
        }
        draw = await ApplyEffects(draw, plan.Local, frame, sample, clip.LocalSeconds, token).ConfigureAwait(false);
        if (layer.Mask is { } mask)
        {
            var original = draw;
            draw = canvas => ShapePass.Mask(canvas, bounds, mask, original);
        }
        draw = await Process(draw, LocalTransform(layer, clip.Transform), plan.Canvas, frame, sample,
            clip.LocalSeconds, token).ConfigureAwait(false);
        return await ApplyEdges(plan, draw, emptyLayer, clip, frame, sample, token).ConfigureAwait(false);
    }

    private async ValueTask<Action<SKCanvas>> ApplyEdges(ComponentRenderPlan plan, Action<SKCanvas> draw,
        Action<SKCanvas> outside, ClipSample clip, FrameContext frame, TimelineSample sample, CancellationToken token)
    {
        var layer = clip.Clip;
        foreach (var edge in plan.Edges)
        {
            var length = Math.Min(layer.Duration, edge.Duration ?? .5);
            var elapsed = edge.Role == EffectRole.Entrance ? clip.LocalSeconds : clip.LocalSeconds - (layer.Duration - length);
            if (elapsed < 0 || elapsed >= length)
            {
                continue;
            }
            var incoming = edge.Role == EffectRole.Entrance;
            draw = await RunGraph(edge, frame, sample, elapsed, incoming ? outside : draw, token,
                incoming ? draw : outside, elapsed / length).ConfigureAwait(false);
        }
        return draw;
    }

    private async ValueTask<Action<SKCanvas>> ApplyEffects(Action<SKCanvas> picture, EffectInstance[] effects,
        FrameContext frame, TimelineSample sample, double local, CancellationToken token)
    {
        foreach (var effect in effects)
        {
            token.ThrowIfCancellationRequested();
            picture = await RunGraph(effect, frame, sample, local, picture, token).ConfigureAwait(false);
        }
        return picture;
    }

    private async ValueTask<Action<SKCanvas>> Process(Action<SKCanvas> source, ClipTransform transform,
        EffectInstance[] effects, FrameContext frame, TimelineSample sample, double local, CancellationToken token)
    {
        if (effects.Length == 0)
        {
            if (source.Target is ImageLayer image && transform.Opacity == 1 && transform.BlendMode == BlendMode.Normal)
            {
                return image.Transform(transform, Size);
            }
            return canvas => LayerPass.Apply(canvas, Size, transform, source);
        }
        var geometry = transform with { Opacity = 1, BlendMode = BlendMode.Normal };
        Action<SKCanvas> result = source.Target switch
        {
            VideoLayer when LayerPass.Matrix(geometry, Size).IsIdentity => source,
            ImageLayer imageLayer => imageLayer.Transform(geometry, Size),
            _ => canvas => LayerPass.Apply(canvas, Size, geometry, source)
        };
        result = await ApplyEffects(result, effects, frame, sample, local, token).ConfigureAwait(false);
        if (transform.Opacity == 1 && transform.BlendMode == BlendMode.Normal)
        {
            return result;
        }
        var style = new ClipTransform { Opacity = transform.Opacity, BlendMode = transform.BlendMode };
        return canvas => LayerPass.Apply(canvas, Size, style, result);
    }

    private void DrawImage(SKCanvas canvas, SKImage image, SKSizeI? logical = null) =>
        canvas.DrawImage(image, LayerPass.Cover(logical ?? new(image.Width, image.Height), Size),
            new SKSamplingOptions(SKFilterMode.Linear));
}
