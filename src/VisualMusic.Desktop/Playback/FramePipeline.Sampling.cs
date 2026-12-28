using SkiaSharp;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Application.Projects;
using VisualMusic.Graph;
using VisualMusic.Media;
using VisualMusic.Rendering;
using VisualMusic.Timeline;

namespace VisualMusic.Desktop.Playback;

internal sealed partial class FramePipeline
{
    private static Guid Binding(EffectInstance effect, VisualNode node) =>
        effect.Bindings.GetValueOrDefault(node.Id.ToString("N"), node.AssetId ?? Guid.Empty);

    private SampledSource Source(TimelineSample sample, Guid id)
    {
        foreach (var track in sample.Tracks)
        {
            if (track.Track.Id == id && track.Clips.FirstOrDefault() is { Clip.AssetId: { } asset } clip)
            {
                return new(asset, clip.SourceSeconds);
            }
        }
        return tracks.ContainsKey(id) || scores.ContainsKey(id) ? new(id, sample.Seconds) : default;
    }

    private AudioAnalysis Analyze(SampledSource input) => tracks.TryGetValue(input.AssetId, out var source)
        ? source.Analyze(input.Seconds, 96) : AudioAnalysis.Silence(96);

    private IEnumerable<Guid> SpectrumSources()
    {
        foreach (var effect in ProjectReferences.Effects(file.Document.Sequence).Where(e => e.Enabled))
        {
            var program = programs[effect.GraphId];
            foreach (var node in program.Nodes.Where(n => n.Kind == "DualSpectrum"))
            {
                if (program.InputNode(node, "audio") is not { } source)
                {
                    continue;
                }
                var id = Binding(effect, source);
                if (tracks.ContainsKey(id))
                {
                    yield return id;
                }
                else if (file.Document.Sequence.Tracks.FirstOrDefault(t => t.Id == id) is { } track)
                {
                    foreach (var asset in track.Clips.Select(c => c.AssetId).OfType<Guid>().Where(tracks.ContainsKey))
                    {
                        yield return asset;
                    }
                }
            }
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

    private FrameAnchor Anchor(TimelineSample sample, Guid binding)
    {
        if (binding != Guid.Empty)
        {
            foreach (var track in sample.Tracks)
            {
                var selected = track.Track.Id == binding && track.Clips.Length > 0
                    ? track.Clips[track.Progress >= .5 ? track.Clips.Length - 1 : 0]
                    : track.Clips.FirstOrDefault(c => c.Clip.Id == binding);
                if (selected?.Clip.AssetId is not { } id)
                {
                    continue;
                }
                var size = images.TryGetValue(id, out var image) ? new SKSizeI(image.Width, image.Height)
                    : videos.TryGetValue(id, out var video) ? new SKSizeI(video.Width, video.Height) : Size;
                var rect = LayerPass.Cover(size, Size);
                var point = LayerPass.Matrix(selected.Transform, Size).MapPoint(
                    rect.Left + rect.Width * (float)selected.Clip.FocusX, rect.Top + rect.Height * (float)selected.Clip.FocusY);
                foreach (var parent in file.Document.Sequence.Hierarchy(track.Track))
                {
                    var transform = sample.Tracks.First(t => t.Track.Id == parent.Id).Transform;
                    point = LayerPass.Matrix(transform, Size).MapPoint(point);
                }
                return new(point.X / Size.Width, point.Y / Size.Height);
            }
        }
        return new(.5f, .5f);
    }
}
