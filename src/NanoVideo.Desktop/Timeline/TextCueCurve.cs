using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TextCueCurve : Control
{
    public static readonly StyledProperty<double> MotionProperty =
        AvaloniaProperty.Register<TextCueCurve, double>(nameof(Motion));

    static TextCueCurve()
    {
        AffectsRender<TextCueCurve>(MotionProperty, DataContextProperty);
    }

    public double Motion { get => GetValue(MotionProperty); set => SetValue(MotionProperty, value); }

    public TextCueCurve()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (DataContext is not TextTimingViewModel model || Bounds.Width <= 0)
        {
            return;
        }
        var width = Bounds.Width - 2;
        var height = Bounds.Height - 4;
        var group = model.Layer.CueMotions.ElementAtOrDefault((int)Motion) ?? [];
        var palette = new WorkbenchPalette(this);
        var border = new Pen(palette.Border);
        var curve = new Pen(palette.Accent, 1.6);
        for (var i = 0; i <= 4; i++)
        {
            var x = 1 + width * i / 4;
            context.DrawLine(border, new(x, 2), new(x, height + 2));
        }
        Point Sample(double t)
        {
            var value = AnimationCurve.Sample(group, nameof(GlyphTransform.Opacity), t, t * 4);
            return new(1 + width * t, 2 + height * (1 - Math.Clamp(value, 0, 1)));
        }
        var last = Sample(0);
        var steps = Math.Max(1, (int)Math.Ceiling(width));
        for (var i = 1; i <= steps; i++)
        {
            var point = Sample((double)i / steps);
            context.DrawLine(curve, last, point);
            last = point;
        }
    }
}
