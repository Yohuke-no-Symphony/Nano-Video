using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Timeline;

internal sealed class SceneStrip(PlaybackViewModel model, SceneDefinition[] scenes) : Control
{
    private static readonly IBrush[] fills = [Brush.Parse("#273D50"), Brush.Parse("#304858")];
    private static readonly IBrush text = Brush.Parse("#C3D8E9");

    public override void Render(DrawingContext context)
    {
        var range = model.Range;
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        for (var i = 0; i < scenes.Length; i++)
        {
            var left = Math.Max(0, range.Pixel(scenes[i].StartSeconds, Bounds.Width));
            var end = i + 1 < scenes.Length ? scenes[i + 1].StartSeconds : range.Duration;
            var width = Math.Min(Bounds.Width, range.Pixel(end, Bounds.Width)) - left;
            if (width <= 1)
            {
                continue;
            }
            context.DrawRectangle(fills[i % 2], null, new(left, 1, width - 1, Bounds.Height - 2), 3, 3);
            if (width > 20)
            {
                using var label = new TextLayout(scenes[i].Title, Typeface.Default, 11, text,
                    textWrapping: TextWrapping.NoWrap, textTrimming: TextTrimming.CharacterEllipsis, maxWidth: width - 12);
                label.Draw(context, new(left + 6, (Bounds.Height - label.Height) / 2));
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && At(e) is { } scene)
        {
            model.Seek(scene.StartSeconds);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var scene = At(e);
        ToolTip.SetTip(this, scene is null ? null : $"{TimelineRange.Format(scene.StartSeconds)}   {scene.Title}");
    }

    private SceneDefinition? At(PointerEventArgs e)
    {
        var time = model.Range.At(e.GetPosition(this).X / Math.Max(Bounds.Width, 1));
        return scenes.LastOrDefault(scene => scene.StartSeconds <= time);
    }
}
