using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private Clip? VfxSource(ProjectDocument document, EffectInstance effect)
    {
        var source = document.Sequence.Tracks.SelectMany(t => t.Clips)
            .FirstOrDefault(c => c.Effects.Any(item => item.Id == effect.Id));
        return source is { ContentDisabled: false, Text: { } text }
            ? source with { Text = fonts.Resolve(text, document.Resources) } : source;
    }

    private VfxEmission? EmitFromContent(VfxPlayback state, double seconds, PropertyFrame? properties)
    {
        if (state.Source is not { ContentDisabled: false } source)
        {
            return null;
        }

        var local = seconds - source.Start;
        var sample = new TimelineSample(seconds, [], null) { Properties = properties };
        var layer = sample.Layer(source, local);
        var timing = ComponentMotion.Timing(layer, local);
        var motion = ComponentMotion.Text(layer, local, properties);
        // Cache only local outlines. Map sample points directly for translation and rotation. Rasterize again for glyph deformation or mask changes.
        if (state.ContentMask is null || state.Painted != layer || motion is not null || timing is not null)
        {
            var bounds = ContentBounds(layer);
            Action<SKCanvas> draw;
            if (layer.Text is { } text)
            {
                draw = canvas => TextPass.Draw(canvas, bounds, text, frameSize: new(Size.Width, Size.Height), motion: motion, fonts: fonts, timing: timing);
            }
            else if (layer.Shape is { } shape)
            {
                draw = canvas => ShapePass.Draw(canvas, bounds, shape);
            }
            else if (layer.AssetId is { } id && importedImages.TryGetValue(id, out var image))
            {
                var placement = Placement(layer, image);
                draw = canvas => DrawPlacedImage(canvas, image, placement, layer.Box?.Fit == ImageFit.Cover);
            }
            else
            {
                return null;
            }
            if (!state.Effect.Local && layer.Mask is { } mask)
            {
                var original = draw;
                draw = canvas => ShapePass.Mask(canvas, bounds, mask, original);
            }
            surfaces.WithInput(draw, input => state.ContentMask = VfxRenderer.ReadMask(input!));
            state.Painted = motion is null ? layer : null;
        }
        if (state.Effect.Local)
        {
            return new(state.ContentMask!);
        }
        var basis = properties?.Transform(layer.Id) ?? TimelineEngine.TransformAt(layer.Transform, layer.Curves, local);
        var transform = ComponentMotion.Apply(layer, basis, local, properties);
        var matrix = LayerPass.Matrix(LocalTransform(layer, transform), Size);
        Vector2 ToCanvas(Vector2 point)
        {
            var value = matrix.MapPoint((float)(point.X * Size.Width), (float)(point.Y * Size.Height));
            return new(value.X / Size.Width, value.Y / Size.Height);
        }
        return new(state.ContentMask!, ToCanvas);
    }
}
