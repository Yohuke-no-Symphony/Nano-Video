using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private static readonly Action<SKCanvas> emptyLayer = _ => { };
    private readonly AsyncLocal<PreviewRender?> renderRequest = new();

    public Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token) =>
        EvaluateAsync(frame, token, false, preview);

    internal Task<Action<SKCanvas>> EvaluatePreviewAsync(FrameContext frame, CancellationToken token,
        PreviewRender? request)
    {
        if (!CanScalePreview)
        {
            request?.UseOriginal();
        }
        return EvaluateAsync(frame, token, false, preview, request, compositions.Count == 0 ? null : PublishInstances);
    }

    private async Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token, bool transparent,
        FramePreview? snapshot, PreviewRender? request = null, Action<CompositionFrameResults>? capture = null)
    {
        token.ThrowIfCancellationRequested();
        frame = file.Document.Range.Map(frame, SourceDuration);
        evaluating.Value = snapshot;
        renderRequest.Value = request;
        var current = snapshot?.Engine ?? engine;
        var inputs = snapshot is null ? propertySet : snapshot.Properties;
        frame = Describe(frame, current);
        var properties = inputs is null ? null : await EvaluatePropertiesAsync(inputs, frame, token).ConfigureAwait(false);
        var sample = current.At(frame.SourceSeconds, properties);
        Dictionary<Guid, CompositionFrameResults>? children = capture is not null && compositions.Count > 0 ? [] : null;
        var result = await ComposeTracks(frame, sample, token, children).ConfigureAwait(false);
        if (capture is not null)
        {
            token.ThrowIfCancellationRequested();
            var drivers = transparent ? properties?.CaptureDriverResults() : null;
            capture(new(snapshot, frame.SourceSeconds, drivers, children?.AsReadOnly()));
        }
        return canvas =>
        {
            gate.EnterReadLock();
            try
            {
                if (!disposed)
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

    private async Task<VideoFrame> ReadFrameAsync(Guid id, VideoSource video, double seconds, CancellationToken token,
        bool allowScale = true)
    {
        var previous = video.Backend;
        var frame = allowScale && renderRequest.Value is { Divisor: > 1 } request
            ? await proxies.ReadAsync(video, seconds, request, token).ConfigureAwait(false)
            : await video.GetFrameAsync(seconds, token).ConfigureAwait(false);
        if (decoderSelected is not null && video.Backend is { } backend && backend != previous)
        {
            var asset = file.Document.Assets.First(item => item.Id == id);
            decoderSelected(asset.Name, backend, video.FallbackReason);
        }
        return frame;
    }

    private ValueTask<Action<SKCanvas>> ComposeTracks(FrameContext frame, TimelineSample sample, CancellationToken token,
        Dictionary<Guid, CompositionFrameResults>? instances = null)
    {
        var layers = sample.Tracks.Where(t => t.PictureVisible &&
                (t.Track.Kind == TrackKind.Group || t.Clips.Length > 0 && t.Clips[0].Clip.HasPicture))
            .Reverse().OrderBy(order.Resolve).ToLookup(t => t.Track.ParentId);
        async ValueTask<Action<SKCanvas>> Group(Guid? parent)
        {
            List<Action<SKCanvas>> children = [];
            foreach (var track in layers[parent])
            {
                token.ThrowIfCancellationRequested();
                Action<SKCanvas> picture;
                if (track.Track.Kind == TrackKind.Group)
                {
                    picture = await Group(track.Track.Id).ConfigureAwait(false);
                }
                else if (track.Clips[0].Clip.Kind == ClipKind.Adjustment)
                {
                    var clip = track.Clips[0];
                    var original = Compose(children.ToArray());
                    children.Clear();
                    var localFrame = frame with { ClipSeconds = clip.LocalSeconds + clip.Clip.LocalOffset, ClipSourceSeconds = clip.SourceSeconds };
                    var adjusted = await Process(original, clip.Transform with { Opacity = 1 },
                        clip.Clip.Effects, localFrame, sample, clip.LocalSeconds, token).ConfigureAwait(false);
                    var layer = sample.Layer(clip.Clip, clip.LocalSeconds);
                    picture = Adjustment(original, adjusted, layer, clip.Transform.Opacity);
                }
                else
                {
                    picture = await Picture(track.Clips[0], frame, sample, token, instances).ConfigureAwait(false);
                    if (track.Transition is { } cut && track.Clips.Length == 2)
                    {
                        var next = await Picture(track.Clips[1], frame, sample, token, instances).ConfigureAwait(false);
                        picture = cut.Effect.Enabled
                            ? await RunGraph(cut.Effect, frame, sample, track.Progress * cut.Duration, picture,
                                token, next, track.Progress).ConfigureAwait(false)
                            : track.Progress < .5 ? picture : next;
                    }
                }
                picture = await Process(picture, track.Transform, track.Track.Effects, frame, sample, sample.Seconds, token)
                    .ConfigureAwait(false);
                children.Add(picture);
            }
            return Compose(children);
        }

        return Group(null);
    }

    private Action<SKCanvas> Adjustment(Action<SKCanvas> original, Action<SKCanvas> adjusted, Clip layer, double opacity)
    {
        if (opacity <= 0)
        {
            return original;
        }
        if (opacity >= 1 && layer.Mask is null)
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
        CancellationToken token, Dictionary<Guid, CompositionFrameResults>? instances)
    {
        frame = frame with { ClipSeconds = clip.LocalSeconds + clip.Clip.LocalOffset, ClipSourceSeconds = clip.SourceSeconds };
        Action<SKCanvas> draw = emptyLayer;
        var source = clip.Clip.Text is { } caption
            ? clip.Clip with { Text = TextStyles.Resolve(caption, file.Document.Resources) } : clip.Clip;
        var layer = sample.Layer(source, clip.LocalSeconds);
        var bounds = ContentBounds(layer);
        if (layer.Kind == ClipKind.Composition)
        {
            draw = await ComposeTimelineAsync(clip, layer.Box, token, instances).ConfigureAwait(false);
        }
        else if (layer.Text is { } text)
        {
            draw = canvas => TextPass.Draw(canvas, bounds, text, FontPath, new SKSize(Size.Width, Size.Height));
        }
        else if (layer.Shape is { } shape)
        {
            draw = canvas => ShapePass.Draw(canvas, bounds, shape);
        }
        else if (clip.Clip.Generator is { } generator)
        {
            draw = await RunGraph(generator, frame, sample, clip.LocalSeconds, draw, token).ConfigureAwait(false);
        }
        else if (clip.Clip.AssetId is { } id)
        {
            if (images.TryGetValue(id, out var image))
            {
                var placement = Placement(layer, image);
                draw = canvas => DrawPlacedImage(canvas, image, placement, layer.Box?.Fit == ImageFit.Cover);
            }
            else if (videos.TryGetValue(id, out var video))
            {
                var decoded = await ReadFrameAsync(id, video, clip.SourceSeconds, token).ConfigureAwait(false);
                draw = canvas =>
                {
                    using var pixels = SKImage.FromPixelCopy(new SKImageInfo(decoded.Width, decoded.Height,
                        SKColorType.Bgra8888, SKAlphaType.Unpremul), decoded.Bgra);
                    DrawPlacedImage(canvas, pixels, LayerLayout.Place(Size, layer.Box, new(video.Width, video.Height)),
                        layer.Box?.Fit == ImageFit.Cover);
                };
            }
        }
        foreach (var effect in layer.Effects.Where(e => e.Local))
        {
            draw = await RunGraph(effect, frame, sample, clip.LocalSeconds, draw, token).ConfigureAwait(false);
        }
        if (layer.Mask is { } mask)
        {
            var original = draw;
            draw = canvas => ShapePass.Mask(canvas, bounds, mask, original);
        }
        return await Process(draw, LocalTransform(layer, clip.Transform), layer.Effects.Where(e => !e.Local).ToArray(), frame, sample, clip.LocalSeconds, token)
            .ConfigureAwait(false);
    }

    private async ValueTask<Action<SKCanvas>> Process(Action<SKCanvas> source, ClipTransform transform,
        EffectInstance[] effects, FrameContext frame, TimelineSample sample, double local, CancellationToken token)
    {
        if (effects.Length == 0)
        {
            return canvas => LayerPass.Apply(canvas, Size, transform, source);
        }
        var geometry = transform with { Opacity = 1, BlendMode = BlendMode.Normal };
        Action<SKCanvas> result = canvas => LayerPass.Apply(canvas, Size, geometry, source);
        foreach (var effect in effects)
        {
            result = await RunGraph(effect, frame, sample, local, result, token).ConfigureAwait(false);
        }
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
