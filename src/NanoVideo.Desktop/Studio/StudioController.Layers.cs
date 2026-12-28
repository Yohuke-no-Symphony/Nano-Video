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
        void Swatch(string title, uint color, Action<uint> set)
        {
            var field = InspectorRow.ColorValue($"#{color:X8}");
            SequenceText(title, field.Text!, value => set(Color.Parse(value).ToUInt32()), input: field);
        }
        var box = clip.Box ?? new LayerBox(Document.Width, Document.Height, ImageFit.Cover);
        if (clip.Text is { } text)
        {
            SequenceText("文字内容", text.Content, value => SequenceEditor.ChangeText(clip.Id, value));
            SequenceText("字体", text.Family, value => Change(c => c with { Text = text with { Family = value } }));
            SequenceFlag("粗体", text.Bold, value => Change(c => c with { Text = text with { Bold = value } }));
            Swatch("颜色", text.Color, value => Change(c => c with { Text = text with { Color = value } }));
            SequenceNumber("行高", text.LineHeight, value => Change(c => c with
            {
                Text = text with { LineHeight = Math.Clamp(value, .5, 5) }
            }));
            SequenceChoice("对齐", text.Alignment, "Paragraph",
                value => Change(c => c with { Text = text with { Alignment = value } }));
        }
        if (clip.Shape is { } shape)
        {
            void Shape(ShapeLayer value) => Change(c => c with { Shape = value });
            SequenceChoice("形状", shape.Kind, "Vector", kind => Shape(shape with
            {
                Kind = kind,
                Points = InitialPoints(shape.Points, box.Width, box.Height),
                StrokeWidth = kind == VectorKind.Path ? Math.Max(1, shape.StrokeWidth) : shape.StrokeWidth
            }));
            Swatch("填充颜色", shape.Fill, value => Shape(shape with { Fill = value }));
            SequenceFlag("渐变填充", shape.GradientEnd.HasValue,
                value => Shape(shape with { GradientEnd = value ? shape.Fill : null }));
            if (shape.GradientEnd is { } end)
            {
                Swatch("渐变终点", end, value => Shape(shape with { GradientEnd = value }));
                SequenceFlag("径向渐变", shape.Radial, value => Shape(shape with { Radial = value }));
            }
            Swatch("描边颜色", shape.Stroke, value => Shape(shape with { Stroke = value }));
            if (shape.Kind == VectorKind.Path)
            {
                SequenceFlag("闭合路径", shape.Closed, value => Shape(shape with { Closed = value }));
                PointControls(clip, false, shape.Points, box.Width, box.Height);
            }
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video)
        {
            SequenceChoice("图像适配", box.Fit, "ImageFit", fit => Change(c => c with { Box = box with { Fit = fit } }));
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
            properties.Children.Add(new InspectorRow(UiLanguage.Get("LayerReplaceImage"), field));
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video or ClipKind.Text or ClipKind.Shape)
        {
            SequenceNumber("布局宽度", box.Width, value => Change(c => c with { Box = box with { Width = Math.Max(1, value) } }));
            SequenceNumber("布局高度", box.Height, value => Change(c => c with { Box = box with { Height = Math.Max(1, value) } }));
        }
        SequenceFlag("启用蒙版", clip.Mask is not null, enabled => Change(c => c with
        {
            Mask = enabled ? new() { Width = box.Width, Height = box.Height } : null
        }));
        if (clip.Mask is { } mask)
        {
            SequenceChoice("蒙版形状", mask.Kind, "Vector", kind => Change(c => c with
            {
                Mask = mask with { Kind = kind, Points = InitialPoints(mask.Points, mask.Width, mask.Height) }
            }));
            SequenceFlag("反向蒙版", mask.Inverted, value => Change(c => c with { Mask = mask with { Inverted = value } }));
            if (mask.Kind == VectorKind.Path)
            {
                PointControls(clip, true, mask.Points, mask.Width, mask.Height);
            }
        }
        foreach (var key in LayerChannels.Properties(clip))
        {
            InspectChannel(new(track, 0, 0, false, clip, Property: key), UiLanguage.Get("Channel" + key));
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
        var add = Button("添加路径点", () => SequenceEditor.ChangePoints(clip.Id, mask,
            [.. points, new(width / 2, height / 2, -width / 8, 0, width / 8)]));
        var remove = Button("移除末点", () => SequenceEditor.ChangePoints(clip.Id, mask, points[..^1]));
        remove.IsEnabled = points.Length > (mask ? 3 : 2);
        properties.Children.Add(Row(add, remove));
    }
}
