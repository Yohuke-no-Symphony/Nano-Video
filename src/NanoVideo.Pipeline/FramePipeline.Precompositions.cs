using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<Guid, FramePipeline> compositions = [];

    private async Task LoadCompositionsAsync(CancellationToken token, bool trusted,
        IProgress<SpectrumProgress>? spectrumProgress, HardwareMode decodeMode, Lazy<AssetReader> scriptAssets)
    {
        var instances = file.Document.Sequence.Tracks.SelectMany(t => t.Clips)
            .Where(c => c.Kind == ClipKind.Composition);
        var shared = new Dictionary<Guid, FramePipeline>();
        foreach (var clip in instances)
        {
            token.ThrowIfCancellationRequested();
            var child = CompositionGraph.Resolve(file.Document, clip);
            var defaults = clip.TextOverrides.Count == 0 && clip.ImageOverrides.Count == 0 && clip.PropertyOverrides.Length == 0;
            if (defaults && shared.TryGetValue(child.TimelineId, out var existing))
            {
                compositions.Add(clip.Id, existing);
                continue;
            }
            var pipeline = await LoadAsync(file with { Document = child }, token, trusted, spectrumProgress, decodeMode,
                    decoderSelected, shaderCheckpoints, scriptAssets, modules, sharedFonts: fonts)
                .ConfigureAwait(false);
            compositions.Add(clip.Id, pipeline);
            if (defaults)
            {
                shared.Add(child.TimelineId, pipeline);
            }
        }
    }

    private async ValueTask<Action<SKCanvas>> ComposeTimelineAsync(ClipSample clip, LayerBox? box,
        CancellationToken token, Dictionary<Guid, CompositionFrameResults>? instances)
    {
        var child = compositions[clip.Clip.Id];
        child.EnterInstance(clip.Clip.Id, instancePath.Value);
        child.requestedPings.Value = requestedPings.Value;
        var recording = previewRecording.Value;
        child.previewRecording.Value = recording?.ForChild();
        var seconds = clip.SourceSeconds;
        var rate = child.file.Document.FrameRate;
        if (clip.Clip.ExtendSource && seconds >= child.Duration && child.Duration > 0)
        {
            var frames = Math.BitDecrement(child.Duration * rate.Numerator / rate.Denominator);
            seconds = Math.Max(0, Math.Ceiling(frames) - 1) * rate.Denominator / rate.Numerator;
        }
        if (seconds < 0 || seconds >= child.Duration)
        {
            return emptyLayer;
        }
        var index = checked((long)Math.Floor(Math.BitIncrement(seconds * rate.Numerator / rate.Denominator)));
        var context = new FrameContext(index, rate) { AnimationSeconds = seconds };
        var draw = await child.EvaluateAsync(context, token, true, evaluating.Value?.Children?[child], renderRequest.Value,
            instances is null ? null : result => instances[clip.Clip.Id] = result).ConfigureAwait(false);
        box ??= new(Size.Width, Size.Height);
        var placement = LayerLayout.Place(Size, box, child.Size);
        if (recording is not null)
        {
            // Blend each nested composition in isolation at its own resolution. Retain the complete drawing commands for rasterization by the destination backend.
            // This avoids reading a CPU bitmap back at each nesting level and uploading it again to the next layer.
            return canvas =>
            {
                using var recorder = new SKPictureRecorder();
                draw(recorder.BeginRecording(SKRect.Create(child.Size.Width, child.Size.Height)));
                using var source = recorder.EndRecording();
                using var image = SKImage.FromPicture(source, child.Size);
                DrawPlacedImage(canvas, image, placement, box.Fit == ImageFit.Cover);
            };
        }
        return canvas => child.surfaces.WithInput(draw, image =>
        {
            if (image is not null)
            {
                DrawPlacedImage(canvas, image, placement, box.Fit == ImageFit.Cover);
            }
        });
    }
}
