using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectLayer(Track track, Clip clip)
    {
        if (!clip.HasPicture)
        {
            return;
        }
        void Change(Func<Clip, Clip> edit) => SequenceEditor.Commit(sequence =>
            TimelineProperties.ChangeClip(sequence, clip.Id, edit));
        void Swatch(string key, UiLabel title, uint color, Action<uint> set)
        {
            var field = InspectorRow.ColorValue($"#{color:X8}");
            var grid = SequenceText(title, field.Text!, value => set(Color.Parse(value).ToUInt32()), input: field);
            VariableBinding(grid, clip.Id, key);
        }
        var box = clip.Box ?? new LayerBox(Document.Width, Document.Height, ImageFit.Cover);
        if (clip.Shape is { } shape)
        {
            void Shape(ShapeLayer value) => Change(c => c with { Shape = value });
            SequenceChoice(UiLanguage.Resource("LayerShape"), shape.Kind, "Vector", kind => Shape(shape with
            {
                Kind = kind,
                Points = LayerClips.InitialPoints(shape.Points, box.Width, box.Height),
                StrokeWidth = kind == VectorKind.Path ? Math.Max(1, shape.StrokeWidth) : shape.StrokeWidth
            }));
            Swatch(nameof(shape.Fill), UiLanguage.Resource("LayerFill"), shape.Fill, value => Shape(shape with { Fill = value }));
            SequenceFlag(UiLanguage.Resource("LayerGradientOn"), shape.GradientEnd.HasValue,
                value => Shape(shape with { GradientEnd = value ? shape.Fill : null }));
            if (shape.GradientEnd is { } end)
            {
                Swatch(nameof(shape.GradientEnd), UiLanguage.Resource("LayerGradient"), end, value => Shape(shape with { GradientEnd = value }));
                VariableBinding(SequenceFlag(UiLanguage.Resource("LayerRadial"), shape.Radial, value => Shape(shape with { Radial = value })),
                    clip.Id, nameof(shape.Radial));
            }
            Swatch(nameof(shape.Stroke), UiLanguage.Resource("LayerStroke"), shape.Stroke, value => Shape(shape with { Stroke = value }));
            if (shape.Kind == VectorKind.Path)
            {
                VariableBinding(SequenceFlag(UiLanguage.Resource("LayerClosed"), shape.Closed, value => Shape(shape with { Closed = value })),
                    clip.Id, nameof(shape.Closed));
                PointControls(clip, false, shape.Points, box.Width, box.Height);
            }
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video)
        {
            var fitRow = SequenceChoice(UiLanguage.Resource("LayerImageFit"), box.Fit, "ImageFit",
                fit => Change(c => c with { Box = box with { Fit = fit } }));
            VariableBinding(fitRow, clip.Id, nameof(LayerBox.Fit));
        }
        foreach (var key in LayerChannels.Properties(clip))
        {
            if (RigChannels.IsChannel(key) || key.StartsWith("Mask", StringComparison.Ordinal) ||
                clip.Text is not null && key is not ("Reveal" or "Rise" or LayerChannels.LAYOUT_SIZE))
            {
                continue;
            }
            InspectChannel(new(track, 0, 0, false, clip, Property: key), UiLanguage.Resource("Channel" + key));
        }
    }

    private void InspectMask(Track track, Clip clip)
    {
        void Change(Func<Clip, Clip> edit) => SequenceEditor.Commit(sequence =>
            TimelineProperties.ChangeClip(sequence, clip.Id, edit));
        if (clip.Mask is { } mask)
        {
            SequenceChoice(UiLanguage.Resource("LayerMaskKind"), mask.Kind, "Vector",
                kind => Change(c => LayerClips.SetMask(Document, c, true, kind)));
            VariableBinding(SequenceFlag(UiLanguage.Resource("LayerMaskInvert"), mask.Inverted,
                value => Change(c => LayerClips.SetMask(Document, c, true, inverted: value))), clip.Id, nameof(mask.Inverted));
            if (mask.Kind == VectorKind.Path)
            {
                PointControls(clip, true, mask.Points, mask.Width, mask.Height);
            }
        }
        foreach (var key in LayerChannels.Properties(clip).Where(k => k.StartsWith("Mask", StringComparison.Ordinal)))
        {
            InspectChannel(new(track, 0, 0, false, clip, Property: key), UiLanguage.Resource("Channel" + key));
        }
    }

    private void PointControls(Clip clip, bool mask, BezierPoint[] points, double width, double height)
    {
        var add = Button(UiLanguage.Resource("LayerPointAdd"), () => SequenceEditor.ChangePoints(clip.Id, mask,
            [.. points, new(width / 2, height / 2, -width / 8, 0, width / 8)]));
        var remove = Button(UiLanguage.Resource("LayerPointRemove"), () => SequenceEditor.ChangePoints(clip.Id, mask, points[..^1]));
        remove.IsEnabled = points.Length > (mask ? 3 : 2);
        properties.Children.Add(Row(add, remove));
    }
}
