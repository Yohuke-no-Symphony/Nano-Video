using SkiaSharp;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;
using VisualMusic.Rendering;
using VisualMusic.Timeline;

namespace VisualMusic.Desktop.Playback;

internal sealed partial class FramePipeline
{
    private static readonly Action<SKCanvas> emptyLayer = _ => { };

    public async Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        frame = file.Document.Range.Map(frame, SourceDuration);
        var sample = engine.At(frame.SourceSeconds);
        frame = frame with
        {
            CanvasWidth = Size.Width,
            CanvasHeight = Size.Height,
            Chapter = sample.Chapter is { } chapter
                ? new(chapter.Index, chapter.Marker.Name, chapter.Elapsed, chapter.Duration) : new(-1, "", 0, 0)
        };
        var layers = sample.Tracks.Where(t => t.Track.Kind is TrackKind.Visual or TrackKind.Group)
            .Reverse().ToLookup(t => t.Track.ParentId);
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
                else
                {
                    picture = await Picture(track.Clips[0], frame, sample, token).ConfigureAwait(false);
                    if (track.Transition is { } cut && track.Clips.Length == 2)
                    {
                        var next = await Picture(track.Clips[1], frame, sample, token).ConfigureAwait(false);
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

        var result = await Group(null).ConfigureAwait(false);
        return canvas =>
        {
            gate.EnterReadLock();
            try
            {
                if (!disposed)
                {
                    using var background = new SKPaint { Color = new(15, 18, 23) };
                    canvas.DrawRect(SKRect.Create(Size.Width, Size.Height), background);
                    result(canvas);
                }
            }
            finally
            {
                gate.ExitReadLock();
            }
        };
    }

    private async ValueTask<Action<SKCanvas>> Picture(ClipSample clip, FrameContext frame, TimelineSample sample,
        CancellationToken token)
    {
        frame = frame with { ClipSeconds = clip.LocalSeconds, ClipSourceSeconds = clip.SourceSeconds };
        Action<SKCanvas> draw = emptyLayer;
        if (clip.Clip.Generator is { } generator)
        {
            draw = await RunGraph(generator, frame, sample, clip.LocalSeconds, draw, token).ConfigureAwait(false);
        }
        else if (clip.Clip.AssetId is { } id)
        {
            if (images.TryGetValue(id, out var image))
            {
                draw = canvas => DrawImage(canvas, image);
            }
            else if (videos.TryGetValue(id, out var video))
            {
                var decoded = await video.GetFrameAsync(clip.SourceSeconds, token).ConfigureAwait(false);
                draw = canvas =>
                {
                    using var pixels = SKImage.FromPixelCopy(new SKImageInfo(decoded.Width, decoded.Height,
                        SKColorType.Bgra8888, SKAlphaType.Unpremul), decoded.Bgra);
                    DrawImage(canvas, pixels);
                };
            }
        }
        return await Process(draw, clip.Transform, clip.Clip.Effects, frame, sample, clip.LocalSeconds, token)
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

    private void DrawImage(SKCanvas canvas, SKImage image) =>
        canvas.DrawImage(image, LayerPass.Cover(new(image.Width, image.Height), Size),
            new SKSamplingOptions(SKFilterMode.Linear));
}
