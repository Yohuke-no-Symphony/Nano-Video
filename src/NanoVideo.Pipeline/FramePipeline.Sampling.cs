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
        var ids = SourceResolver.Resolve(effect, node);
        if (ids.Length == 0)
        {
            return emptyLayer;
        }
        if (importedImages.TryGetValue(ids[0], out var image))
        {
            var divisor = renderRequest.Value?.Divisor ?? 1;
            var allowLossy = divisor > 1 && renderRequest.Value?.Exact != true;
            return canvas => image.Draw(canvas, LayerPass.Cover(image.LogicalSize, Size), divisor, allowLossy);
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
                using var pixels = VideoPixels.Borrow(decoded);
                DrawImage(canvas, pixels, new(video.Width, video.Height));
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
            return await ComposeTracks(frame with { Text = null }, selected, token).ConfigureAwait(false);
        }
        finally
        {
            pictureRequest.Value = previous;
        }
    }

    private void QueryMarker(FlowStep step, Guid id, TimelineSample sample, FrameRate rate)
    {
        var timeline = evaluating.Value?.Engine ?? engine;
        var marker = timeline.Marker(id);
        var index = Array.FindIndex(evaluating.Value?.Markers ?? file.Document.Sequence.Markers, m => m.Id == id);
        var elapsed = marker is null ? 0 : sample.Seconds - marker.Start;
        var duration = marker?.Duration ?? 0;
        if (marker is { Kind: MarkerKind.Chapter })
        {
            duration = timeline.At(marker.Start, null).Chapter?.Duration ?? 0;
        }
        var active = marker is not null && elapsed >= 0 &&
            elapsed < (duration > 0 ? duration : (double)rate.Denominator / rate.Numerator);
        step.Set("index", (double)index);
        step.Set("elapsed", elapsed);
        step.Set("duration", duration);
        step.Set("progress", duration > 0 ? Math.Clamp(elapsed / duration, 0, 1) : active ? 1d : 0d);
        step.Set("active", active ? 1d : 0d);
    }

    private (TrackSample Track, ClipSample Clip)? TopPicture(TimelineSample sample, Guid[] ids)
    {
        if (ids.Length != 0)
        {
            foreach (var track in order.FrontToBack(sample))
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

    private void QueryLayer(FlowStep step, TimelineSample sample, Guid[] ids)
    {
        var transform = TopPicture(sample, ids)?.Clip.Transform;
        step.Set("active", transform is null ? 0d : 1d);
        step.Set("position", transform?.Position ?? default);
        step.Set("anchor", transform?.Anchor ?? default);
        step.Set("scale", transform?.Scale ?? default);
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
        var layer = sample.Layer(selected.Clip, selected.LocalSeconds);
        var rect = ContentBounds(layer);
        var point = LayerPass.Matrix(LocalTransform(layer, selected.Transform), Size).MapPoint(
            rect.Left + rect.Width * (float)layer.Focus.X, rect.Top + rect.Height * (float)layer.Focus.Y);
        foreach (var parent in file.Document.Sequence.Hierarchy(source.Track.Track))
        {
            var transform = sample.Tracks.First(t => t.Track.Id == parent.Id).Transform;
            point = LayerPass.Matrix(transform, Size).MapPoint(point);
        }
        return new(point.X / Size.Width, point.Y / Size.Height);
    }
}
