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
        void Swatch(UiLabel title, uint color, Action<uint> set)
        {
            var field = InspectorRow.ColorValue($"#{color:X8}");
            SequenceText(title, field.Text!, value => set(Color.Parse(value).ToUInt32()), input: field);
        }
        var box = clip.Box ?? new LayerBox(Document.Width, Document.Height, ImageFit.Cover);
        if (clip.Text is { } text)
        {
            SequenceText(UiLanguage.Resource("LayerContent"), text.Content, value => SequenceEditor.ChangeText(clip.Id, value));
            SequenceText(UiLanguage.Resource("LayerFamily"), text.Family, value => Change(c => c with { Text = text with { Family = value } }));
            SequenceFlag(UiLanguage.Resource("LayerBold"), text.Bold, value => Change(c => c with { Text = text with { Bold = value } }));
            Swatch(UiLanguage.Resource("SequenceColor"), text.Color, value => Change(c => c with { Text = text with { Color = value } }));
            SequenceNumber(UiLanguage.Resource("LineHeight"), text.LineHeight, value => Change(c => c with
            {
                Text = text with { LineHeight = Math.Clamp(value, .5, 5) }
            }));
            SequenceChoice(UiLanguage.Resource("LayerAlignment"), text.Alignment, "Paragraph",
                value => Change(c => c with { Text = text with { Alignment = value } }));
        }
        if (clip.Shape is { } shape)
        {
            void Shape(ShapeLayer value) => Change(c => c with { Shape = value });
            SequenceChoice(UiLanguage.Resource("LayerShape"), shape.Kind, "Vector", kind => Shape(shape with
            {
                Kind = kind,
                Points = InitialPoints(shape.Points, box.Width, box.Height),
                StrokeWidth = kind == VectorKind.Path ? Math.Max(1, shape.StrokeWidth) : shape.StrokeWidth
            }));
            Swatch(UiLanguage.Resource("LayerFill"), shape.Fill, value => Shape(shape with { Fill = value }));
            SequenceFlag(UiLanguage.Resource("LayerGradientOn"), shape.GradientEnd.HasValue,
                value => Shape(shape with { GradientEnd = value ? shape.Fill : null }));
            if (shape.GradientEnd is { } end)
            {
                Swatch(UiLanguage.Resource("LayerGradient"), end, value => Shape(shape with { GradientEnd = value }));
                SequenceFlag(UiLanguage.Resource("LayerRadial"), shape.Radial, value => Shape(shape with { Radial = value }));
            }
            Swatch(UiLanguage.Resource("LayerStroke"), shape.Stroke, value => Shape(shape with { Stroke = value }));
            if (shape.Kind == VectorKind.Path)
            {
                SequenceFlag(UiLanguage.Resource("LayerClosed"), shape.Closed, value => Shape(shape with { Closed = value }));
                PointControls(clip, false, shape.Points, box.Width, box.Height);
            }
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video)
        {
            SequenceChoice(UiLanguage.Resource("LayerImageFit"), box.Fit, "ImageFit", fit => Change(c => c with { Box = box with { Fit = fit } }));
        }
        if (clip.Kind == ClipKind.Image)
        {
            var images = Document.Assets.Where(a => a.Kind == AssetKind.Image).ToArray();
            var field = new ComboBox
            {
                ItemsSource = images.Select(a => a.Name).ToArray(),
                SelectedIndex = Array.FindIndex(images, a => a.Id == clip.AssetId),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            field.SelectionChanged += (_, _) =>
            {
                if (field.SelectedIndex >= 0)
                {
                    Change(c => c with { AssetId = images[field.SelectedIndex].Id });
                }
            };
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("LayerReplaceImage"), field));
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video or ClipKind.Text or ClipKind.Shape)
        {
            SequenceNumber(UiLanguage.Resource("LayerContentWidth"), box.Width, value => Change(c => c with { Box = box with { Width = Math.Max(1, value) } }));
            SequenceNumber(UiLanguage.Resource("LayerContentHeight"), box.Height, value => Change(c => c with { Box = box with { Height = Math.Max(1, value) } }));
        }
        SequenceFlag(UiLanguage.Resource("LayerMaskOn"), clip.Mask is not null, enabled => Change(c => c with
        {
            Mask = enabled ? new() { Width = box.Width, Height = box.Height } : null
        }));
        if (clip.Mask is { } mask)
        {
            SequenceChoice(UiLanguage.Resource("LayerMaskKind"), mask.Kind, "Vector", kind => Change(c => c with
            {
                Mask = mask with { Kind = kind, Points = InitialPoints(mask.Points, mask.Width, mask.Height) }
            }));
            SequenceFlag(UiLanguage.Resource("LayerMaskInvert"), mask.Inverted, value => Change(c => c with { Mask = mask with { Inverted = value } }));
            if (mask.Kind == VectorKind.Path)
            {
                PointControls(clip, true, mask.Points, mask.Width, mask.Height);
            }
        }
        foreach (var key in LayerChannels.Properties(clip))
        {
            InspectChannel(new(track, 0, 0, false, clip, Property: key), UiLanguage.Resource("Channel" + key));
        }
    }

    private static BezierPoint[] InitialPoints(BezierPoint[] points, double width, double height) =>
        points.Length > 0 ? points :
        [
            new(0, height, 0, -height / 4, width / 4, -height / 3),
            new(width / 2, 0, -width / 5, 0, width / 5, 0),
            new(width, height, -width / 4, -height / 3, 0, -height / 4)
        ];

    private void PointControls(Clip clip, bool mask, BezierPoint[] points, double width, double height)
    {
        var add = Button(UiLanguage.Resource("LayerPointAdd"), () => SequenceEditor.ChangePoints(clip.Id, mask,
            [.. points, new(width / 2, height / 2, -width / 8, 0, width / 8)]));
        var remove = Button(UiLanguage.Resource("LayerPointRemove"), () => SequenceEditor.ChangePoints(clip.Id, mask, points[..^1]));
        remove.IsEnabled = points.Length > (mask ? 3 : 2);
        properties.Children.Add(Row(add, remove));
    }
}
