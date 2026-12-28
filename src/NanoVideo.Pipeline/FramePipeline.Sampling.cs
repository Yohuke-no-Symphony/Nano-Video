using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using NanoVideo.Localization;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly AsyncLocal<(TimelineSample Sample, Guid[] Effects)?> pictureRequest = new();

    private async ValueTask<Action<SKCanvas>> BoundPicture(EffectInstance effect, VisualNode node,
        TimelineSample sample, FrameContext frame, CancellationToken token)
    {
        var ids = effect.Sources(node.Id.ToString("N"), node.AssetId);
        if (ids.Length == 0)
        {
            return emptyLayer;
        }
        if (images.TryGetValue(ids[0], out var image))
        {
            return canvas => DrawImage(canvas, image);
        }
        if (videos.TryGetValue(ids[0], out var video))
        {
            if (sample.Seconds < 0 || sample.Seconds >= video.DurationSeconds)
            {
                return emptyLayer;
            }
            var decoded = await ReadFrameAsync(ids[0], video, sample.Seconds, token).ConfigureAwait(false);
            return canvas =>
            {
                using var pixels = SKImage.FromPixelCopy(new SKImageInfo(decoded.Width, decoded.Height,
                    SKColorType.Bgra8888, SKAlphaType.Unpremul), decoded.Bgra);
                DrawImage(canvas, pixels);
            };
        }

        var previous = pictureRequest.Value;
        if (previous is { } path && path.Effects.Contains(effect.Id))
        {
            throw new InvalidDataException(LanguageCatalog.Format("PipelinePictureCycle", NodeLabels.Title(node)));
        }
        var rows = new Dictionary<Guid, TrackSample>();
        foreach (var track in sample.Tracks.Where(t => t.PictureVisible && t.Track.Kind == TrackKind.Standard))
        {
            var clips = track.Clips.Where(c => c.Clip.HasPicture &&
                (ids.Contains(track.Track.Id) || ids.Contains(c.Clip.Id))).ToArray();
            if (clips.Length == 0)
            {
                continue;
            }
            rows[track.Track.Id] = track with { Clips = clips, Transition = clips.Length == 2 ? track.Transition : null };
            foreach (var parent in file.Document.Sequence.Hierarchy(track.Track).Skip(1))
            {
                rows[parent.Id] = sample.Tracks.First(t => t.Track.Id == parent.Id);
            }
        }
        if (rows.Count == 0)
        {
            return emptyLayer;
        }
        var selected = sample with
        {
            Tracks = sample.Tracks.Where(t => rows.ContainsKey(t.Track.Id)).Select(t => rows[t.Track.Id]).ToArray()
        };
        pictureRequest.Value = (sample, [.. previous?.Effects ?? [], effect.Id]);
        try
        {
            return await ComposeTracks(frame, selected, token).ConfigureAwait(false);
        }
        finally
        {
            pictureRequest.Value = previous;
        }
    }

    private void QueryMarker(FlowStep step, Guid id, TimelineSample sample, FrameRate rate)
    {
        var marker = engine.Marker(id);
        var index = Array.FindIndex(file.Document.Sequence.Markers, m => m.Id == id);
        var elapsed = marker is null ? 0 : sample.Seconds - marker.Start;
        var duration = marker?.Duration ?? 0;
        if (marker is { Kind: MarkerKind.Chapter })
        {
            duration = engine.At(marker.Start).Chapter?.Duration ?? 0;
        }
        var active = marker is not null && elapsed >= 0 &&
            elapsed < (duration > 0 ? duration : (double)rate.Denominator / rate.Numerator);
        step.Set("index", (double)index);
        step.Set("elapsed", elapsed);
        step.Set("duration", duration);
        step.Set("progress", duration > 0 ? Math.Clamp(elapsed / duration, 0, 1) : active ? 1d : 0d);
        step.Set("active", active ? 1d : 0d);
    }

    private static (TrackSample Track, ClipSample Clip)? TopPicture(TimelineSample sample, Guid[] ids)
    {
        if (ids.Length != 0)
        {
            foreach (var track in sample.Tracks.Where(t => t.PictureVisible))
            {
                var selected = ids.Contains(track.Track.Id) && track.Clips.Length > 0
                    ? track.Clips[track.Progress >= .5 ? track.Clips.Length - 1 : 0]
                    : track.Clips.FirstOrDefault(c => ids.Contains(c.Clip.Id));
                if (selected is null || !selected.Clip.HasPicture)
                {
                    continue;
                }
                return (track, selected);
            }
        }
        return null;
    }

    private static void QueryLayer(FlowStep step, TimelineSample sample, Guid[] ids)
    {
        var transform = TopPicture(sample, ids)?.Clip.Transform;
        step.Set("active", transform is null ? 0d : 1d);
        step.Set("x", transform?.X ?? 0);
        step.Set("y", transform?.Y ?? 0);
        step.Set("anchorX", transform?.AnchorX ?? 0);
        step.Set("anchorY", transform?.AnchorY ?? 0);
        step.Set("scaleX", transform?.ScaleX ?? 0);
        step.Set("scaleY", transform?.ScaleY ?? 0);
        step.Set("rotation", transform?.Rotation ?? 0);
        step.Set("opacity", transform?.Opacity ?? 0);
    }

    private FrameAnchor Anchor(TimelineSample sample, Guid[] ids)
    {
        if (TopPicture(sample, ids) is not { } source)
        {
            return new(.5f, .5f);
        }
        var selected = source.Clip;
        var layer = LayerChannels.At(selected.Clip, selected.LocalSeconds);
        var rect = ContentBounds(layer);
        var point = LayerPass.Matrix(LocalTransform(layer, selected.Transform), Size).MapPoint(
            rect.Left + rect.Width * (float)layer.FocusX, rect.Top + rect.Height * (float)layer.FocusY);
        foreach (var parent in file.Document.Sequence.Hierarchy(source.Track.Track))
        {
            var transform = sample.Tracks.First(t => t.Track.Id == parent.Id).Transform;
            point = LayerPass.Matrix(transform, Size).MapPoint(point);
        }
        return new(point.X / Size.Width, point.Y / Size.Height);
    }
}
